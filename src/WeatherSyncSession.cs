using System;
using System.Collections.Generic;

namespace TSDynamicWeatherEffects
{
    /// <summary>
    /// Authoritative GM -> Player board weather state machine.
    /// Pure C# (no PhotonNetwork or Unity calls) so multiplayer behavior is deterministically unit-testable.
    /// </summary>
    internal sealed class WeatherSyncSession
    {
        private const int MaxUnansweredRequests = 6;
        private const float PublishDebounceSeconds = 0.12f;

        private readonly BoardWeatherStore _store;
        private readonly HashSet<int> _gmActors = new HashSet<int>();
        private readonly Queue<int> _pendingDirectReplies = new Queue<int>();

        private Guid _board;
        private int _localActor;
        private bool _localGm;
        private bool _hadLocalGmOnBoard;
        private bool _hasRemoteSnapshot;
        private int _lastPublisherActor;
        private uint _localRevision = 1;
        private uint _remoteRevision;
        private bool _broadcastPending;
        private bool _broadcastSnap;
        private float _nextSendTime;
        private float _requestInterval = 1.5f;
        private int _unansweredRequests;

        public WeatherSyncSession(BoardWeatherStore store)
        {
            _store = store;
            ActiveState = WeatherState.Default;
        }

        public WeatherState ActiveState { get; private set; }
        public bool CanEdit => _board != Guid.Empty && _localGm;
        public bool IsInRoom => _board != Guid.Empty && _localActor > 0;
        public bool HasRemoteGm => _gmActors.Count > 0 && (!_localGm || _gmActors.Count > 1);
        public bool HasReceivedSync => _hasRemoteSnapshot;

        public bool ConsumeSnapSignal()
        {
            if (!_snapSignal) return false;
            _snapSignal = false;
            return true;
        }

        private bool _snapSignal;

        /// <summary>
        /// Updates local board and role even before Photon room attachment completes.
        /// </summary>
        public void SetBoardContext(Guid board, bool localGm)
        {
            if (board == Guid.Empty)
            {
                ResetBoard();
                return;
            }

            bool boardChanged = _board != board;
            bool roleChanged = _localGm != localGm;
            _board = board;
            _localGm = localGm;

            if (boardChanged)
            {
                _gmActors.Clear();
                _pendingDirectReplies.Clear();
                _localActor = 0;
                _hasRemoteSnapshot = false;
                _lastPublisherActor = 0;
                _remoteRevision = 0;
                _broadcastPending = false;
                _broadcastSnap = false;
                _unansweredRequests = 0;
                _requestInterval = 1.5f;
                _nextSendTime = 0f;
                _hadLocalGmOnBoard = localGm;

                if (localGm)
                {
                    ActiveState = _store != null ? _store.GetOrDefault(board) : WeatherState.Default;
                    _localRevision++;
                    _broadcastPending = true;
                    _broadcastSnap = true;
                }
                else
                {
                    ActiveState = WeatherState.Default;
                }
                _snapSignal = true;
                return;
            }

            if (roleChanged)
            {
                if (localGm)
                {
                    _hadLocalGmOnBoard = true;
                    if (!_hasRemoteSnapshot)
                        ActiveState = _store != null ? _store.GetOrDefault(board) : ActiveState;
                    else
                        _store?.Save(board, ActiveState);

                    _localRevision++;
                    _broadcastPending = true;
                    _broadcastSnap = false;
                    _nextSendTime = 0f;
                }
                else if (!_hadLocalGmOnBoard && !_hasRemoteSnapshot)
                {
                    // Real player without a solo-GM preview keeps Clear weather until GM snapshot arrives.
                    ActiveState = WeatherState.Default;
                    _snapSignal = true;
                }
            }
        }

        public void SetPhotonRoom(Guid board, int localActor, bool localGm, IReadOnlyCollection<int> gmActors)
        {
            SetBoardContext(board, localGm);
            if (board == Guid.Empty || localActor <= 0)
            {
                _localActor = 0;
                _gmActors.Clear();
                _pendingDirectReplies.Clear();
                return;
            }

            bool actorChanged = _localActor != localActor;
            bool gmSetChanged = !SamePositiveSet(_gmActors, gmActors);
            _localActor = localActor;

            _gmActors.Clear();
            if (gmActors != null)
            {
                foreach (int actor in gmActors)
                {
                    if (actor > 0) _gmActors.Add(actor);
                }
            }
            if (localGm) _gmActors.Add(localActor);

            if (actorChanged || gmSetChanged)
            {
                _unansweredRequests = 0;
                _requestInterval = 1.5f;
                if (localGm)
                {
                    _broadcastPending = true;
                    _broadcastSnap = true;
                    _nextSendTime = 0f;
                }
                else if (!_hasRemoteSnapshot)
                {
                    _nextSendTime = 0f;
                }
            }
        }

        public bool TrySetGmState(WeatherState nextState, bool snapImmediate = false)
        {
            if (!CanEdit) return false;
            bool stateChanged = ActiveState != nextState;
            if (!stateChanged && !snapImmediate) return false;

            ActiveState = nextState;
            _store?.Save(_board, nextState);
            _localRevision++;
            _broadcastPending = true;
            _broadcastSnap |= snapImmediate;
            if (snapImmediate)
            {
                _snapSignal = true;
                _nextSendTime = 0f;
            }
            return true;
        }

        public bool TryApplyImmediately()
        {
            if (!CanEdit) return false;
            _localRevision++;
            _broadcastPending = true;
            _broadcastSnap = true;
            _snapSignal = true;
            _nextSendTime = 0f;
            return true;
        }

        public void Receive(int sender, byte[] packet)
        {
            if (_board == Guid.Empty || sender <= 0 || sender == _localActor || packet == null)
                return;

            if (WeatherPacket.TryReadRequest(packet, _board))
            {
                if (IsPrimaryLocalGmPublisher() && !_pendingDirectReplies.Contains(sender))
                {
                    if (_pendingDirectReplies.Count < 32)
                        _pendingDirectReplies.Enqueue(sender);
                }
                return;
            }

            // Strictly enforce that only verified GM actors in the room can publish weather snapshots.
            if (!_gmActors.Contains(sender))
                return;

            if (!WeatherPacket.TryReadSnapshot(packet, _board, out uint revision, out WeatherState incoming, out bool snap))
                return;

            bool publisherChanged = _lastPublisherActor != sender;
            if (!publisherChanged && revision <= _remoteRevision)
                return;

            _lastPublisherActor = sender;
            _remoteRevision = revision;
            _hasRemoteSnapshot = true;
            _unansweredRequests = 0;

            if (_localGm)
            {
                // Keep co-GMs synchronized without triggering an echo broadcast loop.
                ActiveState = incoming;
                _store?.Save(_board, incoming);
                if (revision >= _localRevision) _localRevision = revision + 1;
            }
            else
            {
                ActiveState = incoming;
            }

            if (snap) _snapSignal = true;
        }

        public void Tick(float now, Func<int, byte[], bool> send)
        {
            if (_board == Guid.Empty || _localActor <= 0 || send == null)
                return;

            if (_localGm)
            {
                while (_pendingDirectReplies.Count > 0)
                {
                    int targetActor = _pendingDirectReplies.Peek();
                    byte[] reply = WeatherPacket.EncodeSnapshot(_board, _localRevision, ActiveState, snapImmediate: true);
                    if (!send(targetActor, reply)) break;
                    _pendingDirectReplies.Dequeue();
                }

                if (_broadcastPending && now >= _nextSendTime)
                {
                    _nextSendTime = now + PublishDebounceSeconds;
                    byte[] payload = WeatherPacket.EncodeSnapshot(_board, _localRevision, ActiveState, _broadcastSnap);
                    if (send(0, payload))
                    {
                        _broadcastPending = false;
                        _broadcastSnap = false;
                    }
                }
                return;
            }

            // Player mode: request current board weather from active GM if we haven't received a snapshot yet.
            if (!_hasRemoteSnapshot && _gmActors.Count > 0 &&
                _unansweredRequests < MaxUnansweredRequests && now >= _nextSendTime)
            {
                int gmTarget = SelectGmRequestTarget();
                if (gmTarget >= 0)
                {
                    _nextSendTime = now + _requestInterval;
                    _requestInterval = Math.Min(10f, _requestInterval * 2f);
                    _unansweredRequests++;
                    send(gmTarget, WeatherPacket.EncodeRequest(_board));
                }
            }
        }

        private bool IsPrimaryLocalGmPublisher()
        {
            if (!_localGm || _localActor <= 0) return false;
            // If multiple GMs are online and a player broadcasted a request to all GMs, lowest GM actorId replies
            // unless we were the most recent publisher.
            if (_lastPublisherActor == 0)
            {
                foreach (int gm in _gmActors)
                {
                    if (gm > 0 && gm < _localActor) return false;
                }
            }
            return true;
        }

        private int SelectGmRequestTarget()
        {
            int lowestGm = int.MaxValue;
            int count = 0;
            foreach (int gm in _gmActors)
            {
                if (gm <= 0 || gm == _localActor) continue;
                if (gm < lowestGm) lowestGm = gm;
                count++;
            }
            if (count == 0) return -1;
            return count == 1 ? lowestGm : 0;
        }

        private void ResetBoard()
        {
            _board = Guid.Empty;
            _localActor = 0;
            _localGm = false;
            _hadLocalGmOnBoard = false;
            _hasRemoteSnapshot = false;
            _lastPublisherActor = 0;
            _remoteRevision = 0;
            _broadcastPending = false;
            _broadcastSnap = false;
            _snapSignal = false;
            _gmActors.Clear();
            _pendingDirectReplies.Clear();
            ActiveState = WeatherState.Default;
        }

        private static bool SamePositiveSet(HashSet<int> current, IReadOnlyCollection<int> incoming)
        {
            if (incoming == null) return current.Count == 0;
            int count = 0;
            foreach (int actor in incoming)
            {
                if (actor <= 0) continue;
                if (!current.Contains(actor)) return false;
                count++;
            }
            return count == current.Count;
        }
    }
}
