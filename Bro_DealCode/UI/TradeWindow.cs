
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Bro_Deal.Networking;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace Bro_Deal.UI;

public partial class TradeWindow : Control
{
    private VBoxContainer _playerList = null!;
    private VBoxContainer _inviteList = null!;
    private VBoxContainer _tradePanel = null!;

    private Label _myOfferLabel = null!;
    private Label _theirOfferLabel = null!;
    private Label _statusLabel = null!;

    private OptionButton _relicSelector = null!;
    private Button _offerButton = null!;
    private Button _confirmButton = null!;
    private Button _cancelButton = null!;

    private TradeSession? _activeSession;
    private string? _lastResult;
    private IReadOnlyList<RelicModel> _availableRelics =
        Array.Empty<RelicModel>();


public override void _Ready()
{
    GetNode<Button>("%CloseButton").Pressed += CloseWindow;

    _playerList = GetNode<VBoxContainer>(
        "Window/Margin/MainLayout/Sections/PlayersPanel/PlayerList");

    _inviteList = GetNode<VBoxContainer>(
        "Window/Margin/MainLayout/Sections/PlayersPanel/InviteList");

    _tradePanel = GetNode<VBoxContainer>(
        "Window/Margin/MainLayout/Sections/TradePanel");

    _myOfferLabel = GetNode<Label>(
        "Window/Margin/MainLayout/Sections/TradePanel/Offers/MyOffer/MyOfferLabel");

    _theirOfferLabel = GetNode<Label>(
        "Window/Margin/MainLayout/Sections/TradePanel/Offers/TheirOffer/TheirOfferLabel");

    _statusLabel = GetNode<Label>(
        "Window/Margin/MainLayout/Sections/TradePanel/StatusLabel");

    _confirmButton = GetNode<Button>(
        "Window/Margin/MainLayout/Actions/ConfirmButton");

    _confirmButton.Text = "CONFIRM TRADE";

    _cancelButton = GetNode<Button>(
        "Window/Margin/MainLayout/Actions/CancelButton");

    _relicSelector = new OptionButton
    {
        FitToLongestItem = false,
        ClipText = true,
        CustomMinimumSize = new Vector2(0, 38),
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
    };

    _offerButton = new Button
    {
        Text = "OFFER RELIC",
        CustomMinimumSize = new Vector2(0, 38),
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
    };

    _tradePanel.AddChild(_relicSelector);
    _tradePanel.AddChild(_offerButton);

    _offerButton.Pressed += OfferSelectedRelic;
    _confirmButton.Pressed += ConfirmCurrentTrade;
    _cancelButton.Pressed += CancelCurrentTrade;

    TradeManager.TradeUpdated += OnTradeUpdated;

    RefreshPlayerList();
    RefreshInviteList();
    RefreshTradePanel();
}
    public override void _ExitTree()
    {
        TradeManager.TradeUpdated -= OnTradeUpdated;
    }

    private void CloseWindow()
    {
        QueueFree();
    }

    private void OnTradeUpdated(TradeSession session)
    {
        if (IsQueuedForDeletion())
            return;

        try
        {
            if (session.IsParticipant(RunManager.Instance.NetService.NetId))
            {
                _lastResult = session.Outcome switch
                {
                    TradeOutcome.Applied => "Trade complete. Your relics have been exchanged.",
                    TradeOutcome.Failed => "Trade error. Check both inventories and the game log.",
                    TradeOutcome.Cancelled => "Trade cancelled.",
                    TradeOutcome.Declined => "Invitation declined.",
                    _ => null
                };
            }
            RefreshPlayerList();
            RefreshInviteList();
            RefreshTradePanel();
        }
        catch (Exception ex)
        {
            // A display error must not interrupt a network decision or relic exchange.
            GD.PushError($"[Bro_Deal] Could not refresh trade window: {ex}");
        }
    }

    private void ClearList(VBoxContainer list)
    {
        foreach (Node child in list.GetChildren())
            child.QueueFree();
    }

    private void RefreshPlayerList()
    {
        ClearList(_playerList);

        try
        {
            var playerIds = TradeManager.GetAvailablePlayerIds();

            if (playerIds.Count == 0)
            {
                _playerList.AddChild(new Label
                {
                    Text = "No other players found."
                });

                return;
            }

            foreach (ulong playerId in playerIds)
            {
                string playerName =
                    TradeManager.GetPlayerDisplayName(playerId);

                AddPlayerEntry(playerId, playerName);
            }
        }
        catch (Exception ex)
        {
            GD.PushError(
                $"[Bro_Deal] Could not retrieve players: {ex.Message}");
        }
    }


private void AddPlayerEntry(ulong playerId, string playerName)
{
    ulong localPlayerId = RunManager.Instance.NetService.NetId;

    bool localPlayerBusy = TradeManager.ActiveSessions.Values
        .Any(session => session.IsParticipant(localPlayerId));

    bool targetPlayerBusy = TradeManager.ActiveSessions.Values
        .Any(session => session.IsParticipant(playerId));

    HBoxContainer row = new();

    Label playerLabel = new()
    {
        Text = playerName,
        TooltipText = playerName,
        MouseFilter = MouseFilterEnum.Pass,
        TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
    };

    Button inviteButton = new()
    {
        Text = targetPlayerBusy ? "BUSY" : "INVITE",
        Disabled = localPlayerBusy || targetPlayerBusy
    };

    inviteButton.Pressed += () => InvitePlayer(playerId);

    row.AddChild(playerLabel);
    row.AddChild(inviteButton);

    _playerList.AddChild(row);
}

    private void RefreshInviteList()
    {
        ClearList(_inviteList);

        ulong localPlayerId = RunManager.Instance.NetService.NetId;

        bool foundSession = false;

        foreach (TradeSession session in TradeManager.ActiveSessions.Values)
        {
            if (!session.IsParticipant(localPlayerId))
                continue;

            foundSession = true;

            if (session.CancellationPending && !session.ExchangeStarted)
            {
                AddInviteStatus("Cancellation requested.");
            }
            else if (session.Accepted)
            {
                AddInviteStatus("Invitation accepted.");
            }
            else if (session.PlayerTwoId == localPlayerId)
            {
                AddIncomingInvite(session);
            }
            else
            {
                AddInviteStatus(
                    "Invitation sent — waiting for response.");
            }
        }

        if (!foundSession)
        {
            _inviteList.AddChild(new Label
            {
                Text = "No active invitations."
            });
        }
    }

    private void AddIncomingInvite(TradeSession session)
    {
        VBoxContainer invitation = new();
        HBoxContainer row = new();
        string name = TradeManager.GetPlayerDisplayName(session.PlayerOneId);

        Label label = new()
        {
            Text = $"Invitation from {name}",
            TooltipText = name,
            MouseFilter = MouseFilterEnum.Pass,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };

        Button acceptButton = new()
        {
            Text = "ACCEPT"
        };

        Button declineButton = new()
        {
            Text = "DECLINE"
        };

        acceptButton.Pressed +=
            () => RespondToInvite(session.TradeId, true);

        declineButton.Pressed +=
            () => RespondToInvite(session.TradeId, false);

        invitation.AddChild(label);
        invitation.AddChild(row);
        row.AddChild(acceptButton);
        row.AddChild(declineButton);

        _inviteList.AddChild(invitation);
    }

    private void AddInviteStatus(string status)
    {
        _inviteList.AddChild(new Label
        {
            Text = status
        });
    }

    private void RefreshTradePanel()
    {
        ulong localPlayerId = RunManager.Instance.NetService.NetId;

        _activeSession = TradeManager.ActiveSessions.Values
            .FirstOrDefault(session =>
                session.IsParticipant(localPlayerId));

        _availableRelics = Array.Empty<RelicModel>();
        _relicSelector.Clear();

        if (_activeSession == null)
        {
            _myOfferLabel.Text = "YOUR RELIC";
            _theirOfferLabel.Text = "THEIR RELIC";
            _statusLabel.Text = _lastResult ?? "Invite or accept a player to begin.";

            _relicSelector.Disabled = true;
            _offerButton.Disabled = true;
            _confirmButton.Disabled = true;
            _cancelButton.Disabled = true;

            return;
        }

        TradeSession session = _activeSession;

        bool isPlayerOne = localPlayerId == session.PlayerOneId;

        string myRelicId = isPlayerOne
            ? session.PlayerOneRelicId
            : session.PlayerTwoRelicId;

        string theirRelicId = isPlayerOne
            ? session.PlayerTwoRelicId
            : session.PlayerOneRelicId;

        bool myConfirmed = isPlayerOne
            ? session.PlayerOneConfirmed
            : session.PlayerTwoConfirmed;

        bool theirConfirmed = isPlayerOne
            ? session.PlayerTwoConfirmed
            : session.PlayerOneConfirmed;

        ulong otherPlayerId = isPlayerOne ? session.PlayerTwoId : session.PlayerOneId;
        _myOfferLabel.Text = $"YOUR RELIC\n\n{GetRelicName(localPlayerId, myRelicId)}";
        _theirOfferLabel.Text = $"THEIR RELIC\n\n{GetRelicName(otherPlayerId, theirRelicId)}";

        if (session.ExchangeStarted || session.CancellationPending ||
            session.PreparedLocation.HasValue || (myConfirmed && theirConfirmed))
        {
            _relicSelector.Disabled = true;
            _offerButton.Disabled = true;
            _confirmButton.Disabled = true;
            _cancelButton.Disabled = session.ExchangeStarted || session.CancellationPending;

            if (session.ExchangeStarted)
                _statusLabel.Text = "Exchanging relics…";
            else if (session.CancellationPending)
                _statusLabel.Text = "Waiting for the host to confirm cancellation…";
            else if (session.ExpectedPeers.Count > 0)
                _statusLabel.Text = $"Checking inventories… {session.ReadyPeers.Count} of {session.ExpectedPeers.Count} players ready.";
            else
                _statusLabel.Text = "Both players confirmed. Waiting for the host to finish checking inventories…";
            return;
        }

        if (!session.Accepted)
        {
            _statusLabel.Text = "Waiting for the invitation to be accepted.";

            _relicSelector.Disabled = true;
            _offerButton.Disabled = true;
            _confirmButton.Disabled = true;
            _cancelButton.Disabled = false;

            return;
        }

        Player? localPlayer = TradeManager.GetPlayer(localPlayerId);
        Player? recipient = TradeManager.GetPlayer(otherPlayerId);

        if (localPlayer == null || recipient == null)
        {
            _statusLabel.Text =
                "Could not find both players. Try reopening the window.";

            _relicSelector.Disabled = true;
            _offerButton.Disabled = true;
            _confirmButton.Disabled = true;
            _cancelButton.Disabled = false;

            return;
        }

        _availableRelics = TradeManager.GetAvailableRelics(localPlayer, recipient)
            .Where(relic => relic.Id.ToString() != myRelicId)
            .ToList();

        foreach (RelicModel relic in _availableRelics)
            _relicSelector.AddItem(relic.Title.GetFormattedText());

        _relicSelector.Disabled =
            _availableRelics.Count == 0 || myConfirmed;

        _offerButton.Disabled =
            _availableRelics.Count == 0 || myConfirmed;

        bool bothOffered =
            !string.IsNullOrEmpty(session.PlayerOneRelicId) &&
            !string.IsNullOrEmpty(session.PlayerTwoRelicId);

        _confirmButton.Disabled = !bothOffered || myConfirmed;
        _cancelButton.Disabled = false;

        if (_availableRelics.Count == 0 && string.IsNullOrEmpty(myRelicId))
        {
            _statusLabel.Text = "You have no eligible relics to offer this player.";
        }
        else if (myConfirmed)
        {
            _statusLabel.Text = "You confirmed. Waiting for the other player.";
        }
        else if (theirConfirmed)
        {
            _statusLabel.Text =
                "The other player confirmed their offer. Review both relics and confirm.";
        }
        else if (!string.IsNullOrEmpty(myRelicId) && !bothOffered)
        {
            _statusLabel.Text = "Waiting for the other player to offer a relic.";
        }
        else if (bothOffered)
        {
            _statusLabel.Text = "Review both relics and confirm the trade.";
        }
        else
        {
            _statusLabel.Text = "Select and offer a relic, then confirm the trade.";
        }
    }

    private void OfferSelectedRelic()
    {
        try
        {
            if (_activeSession == null)
                return;

            int selectedIndex = _relicSelector.Selected;

            if (selectedIndex < 0 ||
                selectedIndex >= _availableRelics.Count)
                return;

            ulong localPlayerId = RunManager.Instance.NetService.NetId;

            Player? localPlayer = TradeManager.GetPlayer(localPlayerId);

            if (localPlayer == null)
                throw new InvalidOperationException(
                    "Could not find your player data.");

            RelicModel relic = _availableRelics[selectedIndex];

            TradeManager.OfferRelic(
                _activeSession.TradeId,
                localPlayer,
                relic);

            RefreshTradePanel();
        }
        catch (Exception ex)
        {
            GD.PushError(
                $"[Bro_Deal] Failed to offer relic: {ex.Message}");
        }
    }

    private void ConfirmCurrentTrade()
    {
        try
        {
            if (_activeSession == null)
                return;

            TradeManager.ConfirmTrade(_activeSession.TradeId);

            RefreshTradePanel();
        }
        catch (Exception ex)
        {
            GD.PushError(
                $"[Bro_Deal] Failed to confirm trade: {ex.Message}");
        }
    }

    private void CancelCurrentTrade()
    {
        try
        {
            if (_activeSession == null)
                return;

            TradeManager.CancelTrade(_activeSession.TradeId);

            RefreshTradePanel();
        }
        catch (Exception ex)
        {
            GD.PushError(
                $"[Bro_Deal] Failed to cancel trade: {ex.Message}");
        }
    }

    private void RespondToInvite(ulong tradeId, bool accepted)
    {
        try
        {
            if (accepted)
                TradeManager.AcceptInvite(tradeId);
            else
                TradeManager.DeclineInvite(tradeId);
        }
        catch (Exception ex)
        {
            GD.PushError(
                $"[Bro_Deal] Could not respond to invitation: {ex.Message}");
        }
    }

    private void InvitePlayer(ulong playerId)
    {
        try
        {
            ulong tradeId = TradeManager.InvitePlayer(playerId);

            GD.Print(
                $"[Bro_Deal] Trade {tradeId} invitation sent");
        }
        catch (Exception ex)
        {
            GD.PushError(
                $"[Bro_Deal] Failed to invite player: {ex.Message}");
        }
    }



private string GetRelicName(ulong playerId, string relicId)
{
    if (string.IsNullOrEmpty(relicId))
        return "Not offered";

    Player? player = TradeManager.GetPlayer(playerId);

    if (player == null)
        return "Unknown relic";

    RelicModel? relic = player.Relics.FirstOrDefault(
        r => r.Id.ToString() == relicId);

    return relic?.Title.GetFormattedText() ?? "Unknown relic";
}





}
