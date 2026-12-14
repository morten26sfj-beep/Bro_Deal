
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BaseLib.Abstracts;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Bro_Deal.Networking;

internal enum TradeOutcome
{
    None,
    Declined,
    Cancelled,
    Applied,
    Failed
}

public sealed class TradeSession
{
    public ulong TradeId { get; init; }
    public ulong PlayerOneId { get; init; }
    public ulong PlayerTwoId { get; init; }

    public bool Accepted { get; set; }
    internal TradeOutcome Outcome { get; set; }

    public string PlayerOneRelicId { get; set; } = string.Empty;
    public string PlayerTwoRelicId { get; set; } = string.Empty;

    public bool PlayerOneConfirmed { get; set; }
    public bool PlayerTwoConfirmed { get; set; }
    public bool CancellationPending { get; set; }
    internal RunLocation? PreparedLocation { get; set; }
    internal HashSet<ulong> ExpectedPeers { get; } = new();
    internal HashSet<ulong> ReadyPeers { get; } = new();
    public bool ExchangeStarted { get; set; }

    public bool IsParticipant(ulong playerId)
    {
        return playerId == PlayerOneId || playerId == PlayerTwoId;
    }
}

public static class TradeManager
{
    private static readonly Dictionary<ulong, TradeSession> Sessions = new();

    private static void LogTrade(ulong tradeId, string detail)
    {
        var net = RunManager.Instance.NetService;
        GD.Print($"[Bro_Deal] Trade {tradeId} [{net.Type}] {detail}");
    }

    private static IPlayerCollection? _players;
    private static IRunState? _runState;

    private static AbstractRoom? _tradeRoom;

    public static void SetRunState(IRunState runState)
    {
        if (!ReferenceEquals(_runState, runState))
            Sessions.Clear();

        _runState = runState;
        _players = runState;
        if (!ReferenceEquals(_tradeRoom, runState.CurrentRoom))
            OnRoomChanged();
    }

    internal static void OnRoomChanged()
    {
        _tradeRoom = _runState?.CurrentRoom;
        // Each peer expires its own pending negotiations. An exchange that has
        // started must keep its session until CompleteTradeAsync finishes.
        ExpirePendingTrades();
    }

    internal static void ExpirePendingTrades(ulong? disconnectedPlayer = null)
    {
        var pending = Sessions.Values.Where(s => !s.ExchangeStarted &&
            (disconnectedPlayer == null || s.IsParticipant(disconnectedPlayer.Value))).ToArray();
        foreach (var session in pending)
        {
            LogTrade(session.TradeId, disconnectedPlayer.HasValue
                ? "Expired after player disconnect" : "Expired on room change");
            if (session.PreparedLocation.HasValue)
            {
                var net = RunManager.Instance.NetService;
                try
                {
                    if (net.Type == NetGameType.Host && net.IsConnected)
                    {
                        AuthorizeCancellation(session);
                        continue;
                    }
                    if (net is INetClientGameService client && client.IsConnected &&
                        client.NetClient?.HostNetId is ulong hostId)
                        SendReadiness(session.TradeId, hostId, false);
                }
                catch (Exception ex)
                {
                    GD.PushWarning($"[Bro_Deal] Could not withdraw trade {session.TradeId}: {ex.Message}");
                }
            }

            if (Sessions.Remove(session.TradeId))
                TradeUpdated?.Invoke(session);
        }
    }


    internal static void EndRun()
    {
        // Already-running exchanges retain their own references until their tasks finish.
        if (Sessions.Count > 0)
            GD.Print($"[Bro_Deal] Run ended with {Sessions.Count} tracked trades");
        Sessions.Clear();
        _tradeRoom = null;
        _players = null;
        _runState = null;
    }

    public static event Action<TradeMessage, ulong>? MessageReceived;
    public static event Action<TradeSession>? TradeUpdated;

    public static IReadOnlyDictionary<ulong, TradeSession> ActiveSessions => Sessions;


    internal static bool IsTradingAllowed()
    {
        return _runState != null &&
               _runState.Players.Count > 1 &&
               RunManager.Instance.RunLobby?.Players.Count > 1 &&
               RunManager.Instance.NetService.IsConnected &&
               !CombatManager.Instance.IsInProgress &&
               _tradeRoom != null &&
               // Combat also stops on defeat. Only victory marks the room pre-finished.
               (_tradeRoom is not CombatRoom combat || combat.IsPreFinished) &&
               ReferenceEquals(_tradeRoom, _runState.CurrentRoom);
    }

public static void HandleMessage(ulong networkSenderId, TradeMessage message)
{
    // Reject invalid player IDs.
    if (message.SenderPlayerId == 0 ||
        message.TargetPlayerId == 0 ||
        message.SenderPlayerId == message.TargetPlayerId)
        return;

    var netService = RunManager.Instance.NetService;
    // For a host-approved invitation the payload identifies the two players,
    // even if the host is neither of them. Only the actual host can relay it.
    if (message.Type == TradeMessageType.Invite && message.Accepted)
    {
        if (IsFromHost(netService, networkSenderId) && TryOpenInvitation(message, broadcast: false))
            MessageReceived?.Invoke(message, networkSenderId);
        return;
    }

    if (networkSenderId != message.SenderPlayerId)
        return;

    if (message.Type == TradeMessageType.PrepareTrade)
    {
        if (IsFromHost(netService, networkSenderId))
            RespondToPreparation(message);
        return;
    }

    if (message.Type == TradeMessageType.TradeReady)
    {
        if (netService.Type == NetGameType.Host && netService.IsConnected &&
            message.TargetPlayerId == netService.NetId)
            HandleReadiness(message);
        return;
    }

    // Cancel with Accepted=false is a request. Only the host can accept it.
    if (message.Type == TradeMessageType.TradeCompleted ||
        (message.Type == TradeMessageType.Cancel && message.Accepted))
    {
        if (!IsFromHost(netService, networkSenderId))
            return;

        if (!Sessions.TryGetValue(message.TradeId, out var trade) ||
            message.TargetPlayerId != OtherParticipantOrFirst(trade, networkSenderId) ||
            trade.ExchangeStarted)
        {
            LogTrade(message.TradeId, $"Ignored {message.Type}: missing session, invalid target or exchange underway");
            return;
        }

        if (message.Type == TradeMessageType.Cancel)
            FinishCancellation(trade);
        else if (trade.PreparedLocation.HasValue && MatchesOffers(trade, message))
            StartExchange(trade, broadcast: false);
        else
        {
            LogTrade(message.TradeId, "Ignored completion: no readiness check or mismatched offers");
            return;
        }

        MessageReceived?.Invoke(message, networkSenderId);
        return;
    }

    // Every peer needs the invitation's player IDs to apply the host decision.
    // Local actions are already applied by the sending methods.
    if (message.SenderPlayerId == netService.NetId)
        return;

    switch (message.Type)
    {
        case TradeMessageType.Invite:
            if (netService.Type != NetGameType.Host || !TryOpenInvitation(message, broadcast: true))
                return;
            break;

        case TradeMessageType.InviteResponse:
            HandleInviteResponse(message);
            break;

        case TradeMessageType.Offer:
            HandleOffer(message);
            break;

        case TradeMessageType.Confirmation:
            HandleConfirmation(message);
            break;

        case TradeMessageType.Cancel:
            if (netService.Type != NetGameType.Host || !netService.IsConnected)
                return;
            HandleCancelRequest(message);
            break;

        default:
            return;
    }

    MessageReceived?.Invoke(message, networkSenderId);
}



    private static bool IsFromHost(INetGameService service, ulong senderId) =>
        service is INetClientGameService client &&
        client.Type == NetGameType.Client && client.IsConnected &&
        client.NetClient?.HostNetId == senderId;

    private static bool TryOpenInvitation(TradeMessage message, bool broadcast)
    {
        var lobby = RunManager.Instance.RunLobby;
        if (!IsTradingAllowed() || lobby == null ||
            message.TradeId == 0 || Sessions.ContainsKey(message.TradeId) ||
            !lobby.Players.Any(p => p.id == message.SenderPlayerId) ||
            !lobby.Players.Any(p => p.id == message.TargetPlayerId) ||
            _players?.GetPlayer(message.SenderPlayerId) == null ||
            _players.GetPlayer(message.TargetPlayerId) == null ||
            Sessions.Values.Any(s => s.IsParticipant(message.SenderPlayerId) ||
                                     s.IsParticipant(message.TargetPlayerId)))
        {
            LogTrade(message.TradeId, "Invitation rejected: unavailable players, busy session or invalid trade ID");
            return false;
        }

        var session = new TradeSession
        {
            TradeId = message.TradeId,
            PlayerOneId = message.SenderPlayerId,
            PlayerTwoId = message.TargetPlayerId
        };

        Sessions.Add(session.TradeId, session);
        if (broadcast)
        {
            try
            {
                // Accepted on Invite means host approval only. The invitee still
                // responds separately with InviteResponse before offers unlock.
                CustomMessageWrapper.Send(new TradeMessage
                {
                    Type = TradeMessageType.Invite,
                    SenderPlayerId = session.PlayerOneId,
                    TargetPlayerId = session.PlayerTwoId,
                    TradeId = session.TradeId,
                    Accepted = true
                }, RunManager.Instance.NetService);
            }
            catch
            {
                Sessions.Remove(session.TradeId);
                throw;
            }
        }

        LogTrade(session.TradeId, "Invitation opened");
        TradeUpdated?.Invoke(session);
        return true;
    }

    private static void HandleInviteResponse(TradeMessage message)
    {
        if (!IsTradingAllowed())
            return;

        if (!Sessions.TryGetValue(message.TradeId, out TradeSession? session))
            return;

        if (session.Accepted || message.SenderPlayerId != session.PlayerTwoId ||
            message.TargetPlayerId != session.PlayerOneId)
            return;

        if (!message.Accepted)
        {
            LogTrade(session.TradeId, "Invitation declined");
            session.Outcome = TradeOutcome.Declined;
            Sessions.Remove(message.TradeId);
            TradeUpdated?.Invoke(session);
            return;
        }

        LogTrade(session.TradeId, "Invitation accepted");
        session.Accepted = true;
        TradeUpdated?.Invoke(session);
    }

    private static void HandleOffer(TradeMessage message)
    {
        if (!IsTradingAllowed())
            return;

        if (!Sessions.TryGetValue(message.TradeId, out TradeSession? session))
            return;

        if (session.ExchangeStarted || session.PreparedLocation.HasValue || !session.Accepted ||
            string.IsNullOrWhiteSpace(message.RelicId) ||
            !session.IsParticipant(message.SenderPlayerId))
            return;

        ulong expectedTarget =
            message.SenderPlayerId == session.PlayerOneId
                ? session.PlayerTwoId
                : session.PlayerOneId;

        if (message.TargetPlayerId != expectedTarget)
            return;

        if (_players == null)
            return;

        Player? offeringPlayer = _players.GetPlayer(message.SenderPlayerId);

        if (offeringPlayer == null)
            return;

        RelicModel? offeredRelic = offeringPlayer.Relics
            .FirstOrDefault(relic => relic.Id.ToString() == message.RelicId);

        var recipient = _players.GetPlayer(expectedTarget);
        if (offeredRelic == null || recipient == null || !CanReceive(recipient, offeredRelic))
            return;

        ApplyOffer(session, message.SenderPlayerId, message.RelicId);
    }

    private static void HandleConfirmation(TradeMessage message)
    {
        if (!IsTradingAllowed())
            return;

        if (!Sessions.TryGetValue(message.TradeId, out TradeSession? session))
            return;

        if (session.ExchangeStarted || session.PreparedLocation.HasValue || !session.Accepted || !MatchesOffers(session, message) ||
            string.IsNullOrEmpty(session.PlayerOneRelicId) ||
            string.IsNullOrEmpty(session.PlayerTwoRelicId))
            return;

        ulong expectedTarget =
            message.SenderPlayerId == session.PlayerOneId
                ? session.PlayerTwoId
                : message.SenderPlayerId == session.PlayerTwoId
                    ? session.PlayerOneId
                    : 0;

        if (expectedTarget == 0 ||
            message.TargetPlayerId != expectedTarget)
            return;

        if (message.SenderPlayerId == session.PlayerOneId)
            session.PlayerOneConfirmed = message.Accepted;
        else
            session.PlayerTwoConfirmed = message.Accepted;

        LogTrade(session.TradeId, $"Confirmed P1={session.PlayerOneConfirmed} P2={session.PlayerTwoConfirmed}");
        TradeUpdated?.Invoke(session);

        if (session.PlayerOneConfirmed && session.PlayerTwoConfirmed &&
            RunManager.Instance.NetService.Type == NetGameType.Host)
            BeginPreparation(session);
    }

    private static bool MatchesOffers(TradeSession session, TradeMessage message) =>
        session.PlayerOneRelicId == message.RelicId &&
        session.PlayerTwoRelicId == message.OtherRelicId;

    // Host decisions are broadcast, but the envelope still requires a non-sender target.
    private static ulong OtherParticipantOrFirst(TradeSession session, ulong senderId) =>
        senderId == session.PlayerOneId ? session.PlayerTwoId : session.PlayerOneId;

    private static void HandleCancelRequest(TradeMessage message)
    {
        if (!Sessions.TryGetValue(message.TradeId, out TradeSession? session))
            return;

        if (!session.IsParticipant(message.SenderPlayerId))
            return;

        if (session.ExchangeStarted)
            return;

        ulong expectedTarget =
            message.SenderPlayerId == session.PlayerOneId
                ? session.PlayerTwoId
                : session.PlayerOneId;

        if (message.TargetPlayerId != expectedTarget)
            return;

        AuthorizeCancellation(session);
    }

    private static void AuthorizeCancellation(TradeSession session)
    {
        var host = RunManager.Instance.NetService;
        if (host.Type != NetGameType.Host || !host.IsConnected || session.ExchangeStarted)
            return;

        CustomMessageWrapper.Send(new TradeMessage
        {
            Type = TradeMessageType.Cancel,
            SenderPlayerId = host.NetId,
            TargetPlayerId = OtherParticipantOrFirst(session, host.NetId),
            TradeId = session.TradeId,
            Accepted = true
        }, host);
        FinishCancellation(session);
    }

    private static void FinishCancellation(TradeSession session, TradeOutcome outcome = TradeOutcome.Cancelled)
    {
        session.Outcome = outcome;
        Sessions.Remove(session.TradeId);
        LogTrade(session.TradeId, $"Outcome={outcome}");
        TradeUpdated?.Invoke(session);
    }

    public static IReadOnlyList<ulong> GetAvailablePlayerIds()
    {
        var runManager = RunManager.Instance;

        if (runManager.RunLobby == null)
            return Array.Empty<ulong>();

        ulong localPlayerId = runManager.NetService.NetId;

        return runManager.RunLobby.Players
            .Where(player => player.id != localPlayerId)
            .Select(player => player.id)
            .ToList();
    }

    public static ulong InvitePlayer(ulong targetPlayerId)
    {
        if (!IsTradingAllowed())
            throw new InvalidOperationException(
                "Trading is only available outside combat in multiplayer runs.");

        var runManager = RunManager.Instance;
        var netService = runManager.NetService;

        if (!netService.IsConnected)
            throw new InvalidOperationException(
                "Cannot invite players while disconnected.");

        ulong localPlayerId = netService.NetId;

        if (targetPlayerId == 0 || targetPlayerId == localPlayerId)
            throw new ArgumentException("Invalid target player.");

        var runLobby = runManager.RunLobby;

        if (runLobby == null)
            throw new InvalidOperationException("No active run lobby.");

        if (!runLobby.Players.Any(player => player.id == targetPlayerId))
            throw new InvalidOperationException(
                "Target player is not connected to this run.");

        if (Sessions.Values.Any(session =>
            session.IsParticipant(localPlayerId) ||
            session.IsParticipant(targetPlayerId)))
        {
            throw new InvalidOperationException(
                "One of the players is already in a trade.");
        }

        byte[] randomBytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(8);
        ulong tradeId = BitConverter.ToUInt64(randomBytes);

        while (tradeId == 0 || Sessions.ContainsKey(tradeId))
        {
            randomBytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(8);
            tradeId = BitConverter.ToUInt64(randomBytes);
        }

        TradeMessage message = new()
        {
            Type = TradeMessageType.Invite,
            SenderPlayerId = localPlayerId,
            TargetPlayerId = targetPlayerId,
            TradeId = tradeId
        };

        if (netService.Type == NetGameType.Host)
        {
            if (!TryOpenInvitation(message, broadcast: true))
                throw new InvalidOperationException("The invitation is no longer valid.");
        }
        else if (netService.Type == NetGameType.Client)
        {
            // Wait for the host's decision before reserving either player locally.
            CustomMessageWrapper.Send(message, netService);
        }
        else
        {
            throw new InvalidOperationException("Invitations require a multiplayer host or client.");
        }

        return tradeId;
    }

    public static void AcceptInvite(ulong tradeId)
    {
        RespondToInvite(tradeId, true);
    }

    public static void DeclineInvite(ulong tradeId)
    {
        RespondToInvite(tradeId, false);
    }

    private static void RespondToInvite(ulong tradeId, bool accepted)
    {
        if (!IsTradingAllowed())
            throw new InvalidOperationException(
                "Trading is only available outside combat in multiplayer runs.");

        var runManager = RunManager.Instance;
        var netService = runManager.NetService;

        if (!Sessions.TryGetValue(tradeId, out TradeSession? session))
            throw new InvalidOperationException("Trade invitation not found.");

        ulong localPlayerId = netService.NetId;

        if (session.CancellationPending || session.Accepted)
            return;

        if (session.PlayerTwoId != localPlayerId)
            throw new InvalidOperationException(
                "Only the invited player can respond.");

        TradeMessage message = new()
        {
            Type = TradeMessageType.InviteResponse,
            SenderPlayerId = localPlayerId,
            TargetPlayerId = session.PlayerOneId,
            TradeId = tradeId,
            Accepted = accepted
        };

        CustomMessageWrapper.Send(message, netService);

        if (!accepted)
        {
            LogTrade(session.TradeId, "Invitation declined");
            session.Outcome = TradeOutcome.Declined;
            Sessions.Remove(tradeId);
            TradeUpdated?.Invoke(session);
        }
        else
        {
            LogTrade(session.TradeId, "Invitation accepted");
            session.Accepted = true;
            TradeUpdated?.Invoke(session);
        }
    }

    public static IReadOnlyList<RelicModel> GetAvailableRelics(Player player, Player recipient)
    {
        return player.Relics
            .Where(relic => CanReceive(recipient, relic))
            .ToList();
    }

    public static void OfferRelic(
        ulong tradeId,
        Player localPlayer,
        RelicModel relic)
    {
        if (!IsTradingAllowed())
            throw new InvalidOperationException(
                "Trading is only available outside combat in multiplayer runs.");

        _players = localPlayer.RunState as IPlayerCollection;

        if (_players == null)
            throw new InvalidOperationException("Player collection unavailable.");

        var netService = RunManager.Instance.NetService;

        if (!netService.IsConnected)
            throw new InvalidOperationException("Not connected.");

        ulong localPlayerId = netService.NetId;

        if (localPlayer.NetId != localPlayerId)
            throw new InvalidOperationException(
                "The supplied player is not the local player.");

        if (!Sessions.TryGetValue(tradeId, out TradeSession? session))
            throw new InvalidOperationException("Trade session not found.");

        if (session.CancellationPending || session.PreparedLocation.HasValue)
            return;

        if (!session.Accepted)
            throw new InvalidOperationException(
                "The trade invitation has not been accepted.");

        if (!session.IsParticipant(localPlayerId))
            throw new InvalidOperationException(
                "You are not part of this trade.");

        if (session.ExchangeStarted)
            throw new InvalidOperationException("Trade already started.");

        if (!localPlayer.Relics.Contains(relic))
            throw new InvalidOperationException("You do not own this relic.");

        if (!CanTradeRelic(relic))
            throw new InvalidOperationException("This relic cannot be traded.");

        ulong targetPlayerId =
            localPlayerId == session.PlayerOneId
                ? session.PlayerTwoId
                : session.PlayerOneId;

        var recipient = _players.GetPlayer(targetPlayerId);
        if (recipient == null || !CanReceive(recipient, relic))
            throw new InvalidOperationException(
                "The recipient is unavailable, already owns this relic, or cannot use this character's relic.");

        string relicId = relic.Id.ToString();

        TradeMessage message = new()
        {
            Type = TradeMessageType.Offer,
            SenderPlayerId = localPlayerId,
            TargetPlayerId = targetPlayerId,
            TradeId = tradeId,
            RelicId = relicId
        };

        CustomMessageWrapper.Send(message, netService);

        ApplyOffer(session, localPlayerId, relicId);
    }

    public static void ConfirmTrade(ulong tradeId)
    {
        if (!IsTradingAllowed())
            throw new InvalidOperationException(
                "Trading is only available outside combat in multiplayer runs.");

        var netService = RunManager.Instance.NetService;
        ulong localPlayerId = netService.NetId;

        if (!Sessions.TryGetValue(tradeId, out TradeSession? session))
            throw new InvalidOperationException("Trade session not found.");

        if (session.CancellationPending || session.PreparedLocation.HasValue)
            return;

        if (session.ExchangeStarted || !session.Accepted || !session.IsParticipant(localPlayerId))
            throw new InvalidOperationException("You cannot confirm this trade.");

        if (string.IsNullOrEmpty(session.PlayerOneRelicId) ||
            string.IsNullOrEmpty(session.PlayerTwoRelicId))
            throw new InvalidOperationException(
                "Both players must offer a relic.");

        ulong targetPlayerId =
            localPlayerId == session.PlayerOneId
                ? session.PlayerTwoId
                : session.PlayerOneId;

        TradeMessage message = new()
        {
            Type = TradeMessageType.Confirmation,
            SenderPlayerId = localPlayerId,
            TargetPlayerId = targetPlayerId,
            TradeId = tradeId,
            RelicId = session.PlayerOneRelicId,
            OtherRelicId = session.PlayerTwoRelicId,
            Accepted = true
        };

        CustomMessageWrapper.Send(message, netService);

        HandleConfirmation(message);
    }

    private static void BeginPreparation(TradeSession session)
    {
        var run = RunManager.Instance;
        var net = run.NetService;
        if (run.RunLobby == null || _runState == null || !CanPrepare(session))
        {
            LogTrade(session.TradeId, "Host readiness failed: lobby, session or inventory unavailable");
            AuthorizeCancellation(session);
            return;
        }

        session.ExpectedPeers.UnionWith(run.RunLobby.Players.Select(p => p.id));
        if (!session.ExpectedPeers.Contains(net.NetId) ||
            !session.ExpectedPeers.Contains(session.PlayerOneId) ||
            !session.ExpectedPeers.Contains(session.PlayerTwoId))
        {
            LogTrade(session.TradeId, "Host readiness failed: missing participant");
            AuthorizeCancellation(session);
            return;
        }

        session.PreparedLocation = _runState.RunLocation;
        session.ReadyPeers.Add(net.NetId);
        LogTrade(session.TradeId, $"Readiness started for {session.ExpectedPeers.Count} peers");
        TradeUpdated?.Invoke(session);

        // Use a main-thread timer so a lost reply cannot leave a trade locked.
        try
        {
            var timer = ((SceneTree)Engine.GetMainLoop()).CreateTimer(10, true, false, true);
            timer.Timeout += () =>
            {
                if (Sessions.GetValueOrDefault(session.TradeId) == session && !session.ExchangeStarted)
                {
                    GD.PushWarning($"[Bro_Deal] Trade {session.TradeId} timed out waiting for peers.");
                    AuthorizeCancellation(session);
                }
            };
            CustomMessageWrapper.Send(new TradeMessage
            {
                Type = TradeMessageType.PrepareTrade,
                SenderPlayerId = net.NetId,
                TargetPlayerId = OtherParticipantOrFirst(session, net.NetId),
                TradeId = session.TradeId,
                PlayerOneId = session.PlayerOneId,
                PlayerTwoId = session.PlayerTwoId,
                Location = session.PreparedLocation.Value,
                RelicId = session.PlayerOneRelicId,
                OtherRelicId = session.PlayerTwoRelicId
            }, net);
        }
        catch
        {
            AuthorizeCancellation(session);
            throw;
        }
    }

    private static void RespondToPreparation(TradeMessage message)
    {
        bool ready = false;
        if (Sessions.TryGetValue(message.TradeId, out var session) &&
            message.TargetPlayerId == OtherParticipantOrFirst(session, message.SenderPlayerId) &&
            session.PlayerOneId == message.PlayerOneId && session.PlayerTwoId == message.PlayerTwoId &&
            _runState?.RunLocation == message.Location && MatchesOffers(session, message) &&
            CanPrepare(session))
        {
            session.PreparedLocation = message.Location;
            ready = true;
        }

        if (!ready)
        {
            string reason = session == null ? "missing session"
                : _runState?.RunLocation != message.Location ? "room mismatch"
                : !MatchesOffers(session, message) ? "offer mismatch"
                : session.CancellationPending ? "cancellation pending"
                : !session.PlayerOneConfirmed || !session.PlayerTwoConfirmed ? "missing confirmation"
                : "participant, session or inventory mismatch";
            LogTrade(message.TradeId, $"Readiness rejected: {reason}");
        }
        else
            LogTrade(message.TradeId, "Ready for host decision");

        SendReadiness(message.TradeId, message.SenderPlayerId, ready);
        if (ready && session != null)
            TradeUpdated?.Invoke(session);
    }

    private static void SendReadiness(ulong tradeId, ulong hostId, bool ready)
    {
        var net = RunManager.Instance.NetService;
        CustomMessageWrapper.Send(new TradeMessage
        {
            Type = TradeMessageType.TradeReady,
            SenderPlayerId = net.NetId,
            TargetPlayerId = hostId,
            TradeId = tradeId,
            Accepted = ready
        }, net);
    }

    private static void HandleReadiness(TradeMessage message)
    {
        if (!Sessions.TryGetValue(message.TradeId, out var session) ||
            !session.PreparedLocation.HasValue || session.ExchangeStarted ||
            !session.ExpectedPeers.Contains(message.SenderPlayerId))
            return;

        var lobby = RunManager.Instance.RunLobby;
        if (!message.Accepted || lobby == null ||
            !session.ExpectedPeers.SetEquals(lobby.Players.Select(p => p.id)))
        {
            GD.PushWarning($"[Bro_Deal] Trade {session.TradeId} cancelled during peer validation.");
            AuthorizeCancellation(session);
            return;
        }

        if (!session.ReadyPeers.Add(message.SenderPlayerId))
            return;
        LogTrade(session.TradeId, $"Ready peers={session.ReadyPeers.Count}/{session.ExpectedPeers.Count}");
        if (session.ReadyPeers.SetEquals(session.ExpectedPeers))
            StartExchange(session, broadcast: true);
        else
            TradeUpdated?.Invoke(session);
    }

    private static bool CanPrepare(TradeSession session) =>
        session.Accepted && !session.ExchangeStarted && !session.CancellationPending &&
        session.PlayerOneConfirmed && session.PlayerTwoConfirmed &&
        IsTradingAllowed() && ResolveExchange(session) != null;

    private static (Player First, Player Second, RelicModel One, RelicModel Two)?
        ResolveExchange(TradeSession session)
    {
        var first = _players?.GetPlayer(session.PlayerOneId);
        var second = _players?.GetPlayer(session.PlayerTwoId);
        var one = first?.Relics.FirstOrDefault(r => r.Id.ToString() == session.PlayerOneRelicId);
        var two = second?.Relics.FirstOrDefault(r => r.Id.ToString() == session.PlayerTwoRelicId);
        if (first == null || second == null || one == null || two == null ||
            !CanReceive(first, two) || !CanReceive(second, one))
            return null;

        return (first, second, one, two);
    }

    private static void StartExchange(TradeSession session, bool broadcast)
    {
        if (!IsTradingAllowed() || session.PreparedLocation != _runState?.RunLocation ||
            ResolveExchange(session) is not { } exchange)
        {
            LogTrade(session.TradeId, "Final validation failed: room or inventory changed");
            if (broadcast)
                AuthorizeCancellation(session);
            else
            {
                GD.PushError($"[Bro_Deal] Cannot apply approved trade {session.TradeId}. Check all peers.");
                FinishCancellation(session, TradeOutcome.Failed);
            }
            return;
        }

        session.ExchangeStarted = true;
        LogTrade(session.TradeId, $"Exchange starting P1={session.PlayerOneRelicId} P2={session.PlayerTwoRelicId}");
        TradeUpdated?.Invoke(session);
        TaskHelper.RunSafely(CompleteTradeAsync(session, exchange.First, exchange.Second,
            exchange.One, exchange.Two, broadcast));
    }

    private static bool CanTradeRelic(RelicModel relic) =>
        relic is not MiniatureTent && relic.IsTradable;

    private static bool CanReceive(Player recipient, RelicModel relic) =>
        CanTradeRelic(relic) && !recipient.Relics.Any(r => r.Id == relic.Id) &&
        (recipient.Character.Id == relic.Owner.Character.Id ||
         !ModelDb.AllCharacters.Any(c => c.RelicPool.AllRelicIds.Contains(relic.Id)));

    private static async Task CompleteTradeAsync(TradeSession session, Player first,
        Player second, RelicModel one, RelicModel two, bool broadcast)
    {
        try
        {
            // Inventory relics already have owners. Restore their saved state into fresh instances.
            var oneSave = one.ToSerializable();
            var twoSave = two.ToSerializable();
            var oneCopy = RelicModel.FromSerializable(oneSave);
            var twoCopy = RelicModel.FromSerializable(twoSave);
            if (oneCopy.Id != one.Id || twoCopy.Id != two.Id)
                throw new InvalidOperationException("Relic save data did not restore the offered relics.");
            if (broadcast)
            {
                var net = RunManager.Instance.NetService;
                CustomMessageWrapper.Send(new TradeMessage
                {
                    Type = TradeMessageType.TradeCompleted,
                    SenderPlayerId = net.NetId,
                    TargetPlayerId = OtherParticipantOrFirst(session, net.NetId),
                    TradeId = session.TradeId,
                    RelicId = session.PlayerOneRelicId,
                    OtherRelicId = session.PlayerTwoRelicId
                }, net);
            }

            // The host has already broadcast the decision. Continue toward the same
            // inventory on every peer when a command throws after changing ownership.
            bool hookFailed = false;
            async Task ApplyStep(string step, Func<Task> command, Func<bool> applied)
            {
                try
                {
                    await command();
                }
                catch (Exception ex) when (applied())
                {
                    hookFailed = true;
                    GD.PushError($"[Bro_Deal] Trade {session.TradeId}: {step} changed inventory " +
                        $"but failed afterward. Check relic effects on all peers. {ex}");
                }
                if (!applied())
                    throw new InvalidOperationException($"Trade step failed: {step}");
            }

            try
            {
                await ApplyStep("remove first", () => RelicCmd.Remove(one),
                    () => !first.Relics.Contains(one));
                await ApplyStep("remove second", () => RelicCmd.Remove(two),
                    () => !second.Relics.Contains(two));
                await ApplyStep("give second to first", () => RelicCmd.Obtain(twoCopy, first),
                    () => first.Relics.Contains(twoCopy));
                await ApplyStep("give first to second", () => RelicCmd.Obtain(oneCopy, second),
                    () => second.Relics.Contains(oneCopy));
            }
            catch (Exception ex)
            {
                GD.PushError($"[Bro_Deal] Trade {session.TradeId} interrupted. Check all peers. {ex}");
                // Before either delivery, return missing relics to their owners.
                // Once a delivery has landed, finish the outstanding delivery instead.
                bool delivered = first.Relics.Contains(twoCopy) || second.Relics.Contains(oneCopy);
                await RecoverMissing(one, delivered ? second : first, () => RelicModel.FromSerializable(oneSave));
                await RecoverMissing(two, delivered ? first : second, () => RelicModel.FromSerializable(twoSave));
                return;
            }

            async Task RecoverMissing(RelicModel original, Player destination, Func<RelicModel> restore)
            {
                bool Present(Player player) => player.Relics.Any(r => r.Id == original.Id);
                if (Present(first) || Present(second))
                    return;

                LogTrade(session.TradeId, $"Recovering {original.Id} for {(destination == first ? "P1" : "P2")}");
                try
                {
                    var replacement = restore();
                    if (replacement.Id != original.Id)
                        throw new InvalidOperationException("Unexpected replacement relic.");
                    await RelicCmd.Obtain(replacement, destination);
                }
                catch (Exception recoveryError)
                {
                    GD.PushError($"[Bro_Deal] Trade {session.TradeId} recovery for {original.Id}: {recoveryError}");
                }

                if (!Present(destination))
                    GD.PushError($"[Bro_Deal] Trade {session.TradeId}: {original.Id} still missing for {(destination == first ? "P1" : "P2")}.");
            }

            if (!hookFailed && first.Relics.Contains(twoCopy) && second.Relics.Contains(oneCopy) &&
                !first.Relics.Contains(one) && !second.Relics.Contains(two))
            {
                session.Outcome = TradeOutcome.Applied;
                GD.Print($"[Bro_Deal] Applied trade {session.TradeId} on {RunManager.Instance.NetService.Type}");
            }
        }
        catch (Exception ex)
        {
            GD.PushError($"[Bro_Deal] Trade {session.TradeId} failed: {ex}");
            throw;
        }
        finally
        {
            if (Sessions.TryGetValue(session.TradeId, out var current) && current == session)
            {
                if (session.Outcome != TradeOutcome.Applied)
                {
                    session.Outcome = TradeOutcome.Failed;
                    LogTrade(session.TradeId, "Exchange failed or incomplete. Compare inventories on all peers.");
                }
                Sessions.Remove(session.TradeId);
                TradeUpdated?.Invoke(session);
            }
        }
    }

    private static void ApplyOffer(
        TradeSession session,
        ulong senderPlayerId,
        string relicId)
    {
        if (senderPlayerId == session.PlayerOneId)
        {
            session.PlayerOneRelicId = relicId;
        }
        else if (senderPlayerId == session.PlayerTwoId)
        {
            session.PlayerTwoRelicId = relicId;
        }
        else
        {
            return;
        }

        session.PlayerOneConfirmed = false;
        session.PlayerTwoConfirmed = false;

        LogTrade(session.TradeId, $"Offers P1={session.PlayerOneRelicId} P2={session.PlayerTwoRelicId} (confirmations reset)");
        TradeUpdated?.Invoke(session);
    }

    public static void SetPlayerCollection(IPlayerCollection players)
    {
        _players = players;
    }

    public static Player? GetPlayer(ulong netId)
    {
        return _players?.GetPlayer(netId);
    }

    public static string GetPlayerDisplayName(ulong playerId)
    {
        try
        {
            return PlatformUtil.GetPlayerNameRaw(
                PlatformUtil.PrimaryPlatform,
                playerId);
        }
        catch (Exception ex)
        {
            GD.PushWarning(
                $"[Bro_Deal] Could not retrieve player name: {ex.Message}");

            return $"Player {playerId}";
        }
    }

    public static void CancelTrade(ulong tradeId)
    {
        var netService = RunManager.Instance.NetService;

        if (!Sessions.TryGetValue(tradeId, out TradeSession? session))
            return;

        if (session.ExchangeStarted)
            throw new InvalidOperationException(
                "The relic exchange has already started and cannot be cancelled.");

        ulong localPlayerId = netService.NetId;

        if (!session.IsParticipant(localPlayerId))
            throw new InvalidOperationException(
                "You are not part of this trade.");

        if (!netService.IsConnected)
            throw new InvalidOperationException("Not connected.");

        if (netService.Type == NetGameType.Host)
        {
            AuthorizeCancellation(session);
            return;
        }

        if (netService.Type != NetGameType.Client || session.CancellationPending)
            return;

        // Keep processing incoming offers and host decisions while the request is in flight.
        session.CancellationPending = true;
        try
        {
            CustomMessageWrapper.Send(new TradeMessage
            {
                Type = TradeMessageType.Cancel,
                SenderPlayerId = localPlayerId,
                TargetPlayerId = OtherParticipantOrFirst(session, localPlayerId),
                TradeId = tradeId,
                Accepted = false
            }, netService);
        }
        catch
        {
            session.CancellationPending = false;
            throw;
        }
        LogTrade(session.TradeId, "Cancellation requested");
        TradeUpdated?.Invoke(session);
    }
}
