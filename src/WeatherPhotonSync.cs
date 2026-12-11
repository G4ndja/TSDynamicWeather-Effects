using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx.Logging;

namespace TSDynamicWeatherEffects
{
    /// <summary>
    /// Lazy Photon PUN adapter for GM -> Player weather synchronization (EventCode = 180).
    /// Keeps PhotonNetwork's static constructor isolated until TaleSpire's board session is nominal.
    /// </summary>
    internal sealed class WeatherPhotonSync : IDisposable
    {
        private readonly WeatherSyncSession _session;
        private readonly ManualLogSource _log;
        private RoomChannel _channel;
        private float _retryAt;

        public WeatherPhotonSync(WeatherSyncSession session, ManualLogSource log)
        {
            _session = session;
            _log = log;
        }

        public static bool IsLocalUserGm()
        {
            try { return LocalClient.HasInstance && LocalClient.IsInGmMode; }
            catch { return false; }
        }

        public static bool IsPhotonActorGm(int actorId)
        {
            if (actorId <= 0) return false;
            try
            {
                if (BoardSessionManager.PhotonIdToClientGuid != null &&
                    BoardSessionManager.PhotonIdToClientGuid.TryGetValue(actorId, out ClientGuid clientId))
                {
                    if (BoardSessionManager.ClientsModes != null &&
                        BoardSessionManager.ClientsModes.TryGetValue(clientId, out ClientMode mode))
                        return mode == ClientMode.GameMaster;

                    if (BoardSessionManager.ClientsPlayerGuids != null &&
                        BoardSessionManager.ClientsPlayerGuids.TryGetValue(clientId, out PlayerGuid playerId))
                        return CampaignSessionManager.AreAnyOfPlayersClientsInGmMode(playerId);
                }
            }
            catch { }
            return false;
        }

        public void Tick(float now, Guid activeBoard, bool localGm)
        {
            if (activeBoard == Guid.Empty)
            {
                DetachRoom();
                _session.SetBoardContext(Guid.Empty, false);
                return;
            }

            _session.SetBoardContext(activeBoard, localGm);
            if (now < _retryAt) return;

            try
            {
                if (PhotonConnectionManager.HasInstance &&
                    BoardSessionManager.HasInstance &&
                    BoardSessionManager.InBoard &&
                    BoardSessionManager.HasBoardAndIsInNominalState &&
                    BoardSessionManager.CurrentBoardInfo.IsValid)
                {
                    TickReadyRoom(now, activeBoard, localGm);
                }
                else
                {
                    DetachRoom();
                }
            }
            catch (Exception ex)
            {
                _retryAt = now + 3f;
                _log?.LogWarning("Weather Photon sync will reconnect: " + ex.Message);
                DetachRoom();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void TickReadyRoom(float now, Guid board, bool localGm)
        {
            if (!PhotonNetwork.inRoom || PhotonNetwork.player == null)
            {
                DetachRoom();
                return;
            }

            _channel ??= new RoomChannel(_session, _log);
            _channel.Tick(now, board, PhotonNetwork.player.ID, localGm);
        }

        private void DetachRoom()
        {
            if (_channel == null) return;
            try { _channel.Dispose(); }
            finally
            {
                _channel = null;
                _session.DetachRoom();
            }
        }

        public void Dispose()
        {
            DetachRoom();
            _session.SetBoardContext(Guid.Empty, false);
        }

        private sealed class RoomChannel : IDisposable
        {
            private readonly WeatherSyncSession _session;
            private readonly ManualLogSource _log;
            private readonly Queue<(int sender, byte[] data)> _inbox = new Queue<(int, byte[])>();
            private readonly HashSet<int> _gmActors = new HashSet<int>();
            private readonly Func<int, byte[], bool> _sendDelegate;
            private float _nextRosterCheck;
            private Guid _board;
            private int _localActor;
            private bool _localGm;

            public RoomChannel(WeatherSyncSession session, ManualLogSource log)
            {
                _session = session;
                _log = log;
                _sendDelegate = Send;
                PhotonNetwork.OnEventCall += OnEvent;
            }

            private void OnEvent(byte code, object content, int sender)
            {
                if (code != WeatherPacket.EventCode || sender <= 0 ||
                    !(content is byte[] bytes) || bytes.Length > WeatherPacket.MaxBytes)
                    return;

                lock (_inbox)
                {
                    if (_inbox.Count >= 64) _inbox.Dequeue();
                    _inbox.Enqueue((sender, bytes));
                }
            }

            public void Tick(float now, Guid board, int localActor, bool localGm)
            {
                bool hasIncoming;
                lock (_inbox) hasIncoming = _inbox.Count > 0;

                if (hasIncoming || _board != board || _localActor != localActor || _localGm != localGm || now >= _nextRosterCheck)
                {
                    _board = board;
                    _localActor = localActor;
                    _localGm = localGm;
                    _nextRosterCheck = now + 0.5f;
                    _gmActors.Clear();
                    if (localActor > 0 && localGm) _gmActors.Add(localActor);

                    PhotonPlayer[] others = PhotonNetwork.otherPlayers;
                    if (others != null)
                    {
                        for (int i = 0; i < others.Length; i++)
                        {
                            PhotonPlayer player = others[i];
                            if (player == null || player.IsInactive || player.ID <= 0) continue;
                            if (IsPhotonActorGm(player.ID)) _gmActors.Add(player.ID);
                        }
                    }
                    _session.SetPhotonRoom(board, localActor, localGm, _gmActors);
                }

                if (hasIncoming)
                {
                    for (int i = 0; i < 64; i++)
                    {
                        (int sender, byte[] data) item;
                        lock (_inbox)
                        {
                            if (_inbox.Count == 0) break;
                            item = _inbox.Dequeue();
                        }
                        _session.Receive(item.sender, item.data);
                    }
                }

                _session.Tick(now, _sendDelegate);
            }

            private bool Send(int targetActor, byte[] payload)
            {
                var options = new RaiseEventOptions { CachingOption = EventCaching.DoNotCache };
                if (targetActor > 0) options.TargetActors = new[] { targetActor };
                else options.Receivers = ReceiverGroup.Others;

                try
                {
                    return PhotonNetwork.RaiseEvent(WeatherPacket.EventCode, payload, true, options);
                }
                catch (Exception ex)
                {
                    _log?.LogDebug("Weather sync packet deferred: " + ex.Message);
                    return false;
                }
            }

            public void Dispose()
            {
                try { PhotonNetwork.OnEventCall -= OnEvent; }
                catch { }
                lock (_inbox) _inbox.Clear();
            }
        }
    }
}
