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
        private bool _hasRemoteSnapshot;
        // All edits, including our own pending edit, share the same ordered (revision, author) pair.
        private int _publisher;
        private uint _revision;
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

        public Func<float> ReadSnowCover { private get; set; }
        public bool ConsumeSnapSignal() => ConsumeSnap(out _);

        public bool ConsumeSnap(out float? snowCover)
        {
            snowCover = _snapCover;
            _snapCover = null;
            if (!_snapSignal) return false;
            _snapSignal = false;
            return true;
        }

        private bool _snapSignal;
        private float? _snapCover;
        private bool _allowSnowUpgrade;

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
                _snapCover = null;
                _gmActors.Clear();
                _pendingDirectReplies.Clear();
                _localActor = 0;
                _hasRemoteSnapshot = false;
                _publisher = 0;
                _revision = 0;
                _broadcastPending = false;
                _broadcastSnap = false;
                _unansweredRequests = 0;
                _requestInterval = 1.5f;
                _nextSendTime = 0f;

                if (localGm)
                {
                    ActiveState = _store != null ? _store.GetOrDefault(board) : WeatherState.Default;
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
                    // Becoming a co-GM does not make us the author of another GM's state.
                    if (!_hasRemoteSnapshot)
                        ActiveState = _store != null ? _store.GetOrDefault(board) : ActiveState;
                    else
                        _store?.Save(board, ActiveState);
                }
                else
                {
                    _broadcastPending = _broadcastSnap = false;
                    _pendingDirectReplies.Clear();
                }
            }
        }

        public void SetPhotonRoom(Guid board, int localActor, bool localGm, IReadOnlyCollection<int> gmActors)
        {
            SetBoardContext(board, localGm);
            if (board == Guid.Empty || localActor <= 0)
            {
                DetachRoom();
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
                if (actorChanged || !_gmActors.Contains(_publisher))
                {
                    // Keep the last visible state while waiting, but do not carry a stale
                    // revision across a reconnect or a change of authoritative GM.
                    _hasRemoteSnapshot = false;
                    _publisher = localGm ? localActor : 0;
                    _revision = localGm ? (actorChanged ? 1u : _revision + 1u) : 0u;
                }
                _unansweredRequests = 0;
                _requestInterval = 1.5f;
                if (localGm && _publisher == localActor)
                {
                    if (!_broadcastPending) _broadcastSnap = true;
                    _broadcastPending = true;
                    _nextSendTime = 0f;
                }
                else if (!_hasRemoteSnapshot)
                {
                    _nextSendTime = 0f;
                }
            }
        }

        public void DetachRoom()
        {
            _localActor = _publisher = 0;
            _revision = 0;
            _hasRemoteSnapshot = false;
            _broadcastPending = _broadcastSnap = false;
            _gmActors.Clear();
            _pendingDirectReplies.Clear();
        }

        public bool TrySetGmState(WeatherState nextState, bool snapImmediate = false)
        {
            if (!CanEdit) return false;
            bool stateChanged = ActiveState != nextState;
            if (!stateChanged && !snapImmediate) return false;

            ActiveState = nextState;
            _store?.Save(_board, nextState);
            _publisher = _localActor;
            _revision++;
            _broadcastPending = true;
            _broadcastSnap |= snapImmediate;
            if (snapImmediate)
            {
                _snapCover = null;
                _snapSignal = true;
                _nextSendTime = 0f;
            }
            return true;
        }

        public bool TryApplyImmediately()
        {
            return TrySetGmState(ActiveState, snapImmediate: true);
        }

        public void Receive(int sender, byte[] packet)
        {
            if (_board == Guid.Empty || sender <= 0 || sender == _localActor || packet == null)
                return;

            if (WeatherPacket.TryReadRequest(packet, _board))
            {
                if (_localGm && _publisher == _localActor && !_pendingDirectReplies.Contains(sender))
                {
                    if (_pendingDirectReplies.Count < 32)
                        _pendingDirectReplies.Enqueue(sender);
                }
                return;
            }

            // Strictly enforce that only verified GM actors in the room can publish weather snapshots.
            if (!_gmActors.Contains(sender))
                return;

            if (!WeatherPacket.TryReadSnapshotWithSnow(packet, _board, out uint revision, out WeatherState incoming,
                    out bool snap, out float? snowCover))
                return;

            // Equal revisions are concurrent edits. The same lower actor ID wins on
            // every peer regardless of delivery order, including on both co-GMs.
            if (revision == _revision && sender == _publisher)
            {
                // A v1 reply or a simultaneous broadcast may have arrived first.
                if (_allowSnowUpgrade && snowCover.HasValue && incoming == ActiveState)
                {
                    _snapCover = snowCover;
                    _snapSignal = true;
                    _allowSnowUpgrade = false;
                }
                return;
            }
            if (revision < _revision || (revision == _revision && sender > _publisher))
                return;

            _allowSnowUpgrade = !snowCover.HasValue && (snap || _unansweredRequests > 0);
            _publisher = sender;
            _revision = revision;
            _hasRemoteSnapshot = true;
            _unansweredRequests = 0;
            _broadcastPending = _broadcastSnap = false;
            _pendingDirectReplies.Clear();
            ActiveState = incoming;
            if (_localGm) _store?.Save(_board, incoming);

            _snapCover = snowCover;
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
                    // Reliable, ordered Photon delivery. During settling/melting, send the current
                    // layer first. Older clients ignore the extension and use the normal v1 reply.
                    // Updated clients already know that revision and discard its duplicate.
                    if (!_snapSignal && ReadSnowCover != null)
                    {
                        float cover = ReadSnowCover();
                        float target = ActiveState.Mode == WeatherKind.Snow ? 1f : 0f;
                        if (cover != target && !send(targetActor,
                                WeatherPacket.EncodeSnapshotWithSnow(_board, _revision, ActiveState, true, cover)))
                            break;
                    }
                    byte[] reply = WeatherPacket.EncodeSnapshot(_board, _revision, ActiveState, snapImmediate: true);
                    if (!send(targetActor, reply)) break;
                    _pendingDirectReplies.Dequeue();
                }

                if (_broadcastPending && now >= _nextSendTime)
                {
                    _nextSendTime = now + PublishDebounceSeconds;
                    byte[] payload = WeatherPacket.EncodeSnapshot(_board, _revision, ActiveState, _broadcastSnap);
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
            _localGm = false;
            DetachRoom();
            _snapSignal = false;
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
