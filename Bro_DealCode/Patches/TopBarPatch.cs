
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Runs;
using Bro_Deal.Networking;
using Bro_Deal.UI;

namespace Bro_Deal.Patches;

[HarmonyPatch(typeof(NTopBar), nameof(NTopBar.Initialize))]
internal static class TopBarPatch
{
    private static TradeButton? _tradeButton;
    private static NTopBar? _topBar;
    private static RunLobby? _lobby;

    [HarmonyPostfix]
    private static void InitializePostfix(
        NTopBar __instance,
        IRunState runState)
    {
        DetachTopBar();
        UnsubscribeLobby();
        TradeManager.SetRunState(runState);
        if (runState.Players.Count <= 1)
            return;

        _lobby = RunManager.Instance.RunLobby;
        if (_lobby != null)
        {
            _lobby.RemotePlayerDisconnected += OnRemoteDisconnect;
            _lobby.LocalPlayerDisconnected += EndRun;
            _lobby.PlayerRejoined += OnRejoin;
        }

        _topBar = __instance;
        _topBar.TreeExiting += DetachTopBar;
        RunManager.Instance.RoomEntered += OnRoomChanged;
        RunManager.Instance.RoomExited += OnRoomChanged;
        CombatManager.Instance.CombatEnded += OnCombatEnded;

        var container = __instance.GetNodeOrNull<HBoxContainer>(
            "RightAlignedStuff");

        if (container == null)
            return;

        _tradeButton = container.GetNodeOrNull<TradeButton>("TradeButton");

        if (_tradeButton == null)
        {
            var scene = GD.Load<PackedScene>(
                "res://Bro_DealCode/UI/trade_button.tscn");

            if (scene == null)
            {
                GD.PushError("[Bro_Deal] Could not load trade_button.tscn");
                return;
            }

            _tradeButton = scene.Instantiate<TradeButton>();
            _tradeButton.Name = "TradeButton";

            container.AddChild(_tradeButton);

            var pauseButton = container.GetNodeOrNull<Node>("PauseButton");

            if (pauseButton != null)
                container.MoveChild(_tradeButton, pauseButton.GetIndex());

            GD.Print("[Bro_Deal] Trade button added to top bar.");
        }

        UpdateTradeButtonVisibility();
    }

    private static void UnsubscribeLobby()
    {
        if (_lobby == null)
            return;

        _lobby.RemotePlayerDisconnected -= OnRemoteDisconnect;
        _lobby.LocalPlayerDisconnected -= EndRun;
        _lobby.PlayerRejoined -= OnRejoin;
        _lobby = null;
    }

    internal static void EndRun()
    {
        UnsubscribeLobby();
        DetachTopBar();
        TradeManager.EndRun();
    }

    private static void OnRemoteDisconnect(ulong playerId)
    {
        TradeManager.ExpirePendingTrades(playerId);
        RefreshLobby();
    }

    private static void OnRejoin(RunLobbyPlayer player) => RefreshLobby();

    private static void RefreshLobby()
    {
        if (_tradeButton != null && GodotObject.IsInstanceValid(_tradeButton))
            _tradeButton.CloseTradeWindow();
        UpdateTradeButtonVisibility();
    }

    private static void DetachTopBar()
    {
        RunManager.Instance.RoomEntered -= OnRoomChanged;
        RunManager.Instance.RoomExited -= OnRoomChanged;
        CombatManager.Instance.CombatEnded -= OnCombatEnded;
        if (_topBar != null && GodotObject.IsInstanceValid(_topBar))
            _topBar.TreeExiting -= DetachTopBar;
        if (_tradeButton != null && GodotObject.IsInstanceValid(_tradeButton))
        {
            _tradeButton.CloseTradeWindow();
            _tradeButton.Hide();
        }
        _tradeButton = null;
        _topBar = null;
    }

    private static void OnCombatEnded(CombatRoom room) => UpdateTradeButtonVisibility();

    private static void OnRoomChanged()
    {
        if (_tradeButton != null && GodotObject.IsInstanceValid(_tradeButton))
            _tradeButton.CloseTradeWindow();

        TradeManager.OnRoomChanged();
        UpdateTradeButtonVisibility();
    }

    private static void UpdateTradeButtonVisibility()
    {
        if (_tradeButton != null && GodotObject.IsInstanceValid(_tradeButton))
            _tradeButton.Visible = TradeManager.IsTradingAllowed();
    }
}

// CleanUp disposes the lobby before disconnecting, so its local event can be skipped.
[HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
internal static class RunCleanupPatch
{
    [HarmonyPrefix]
    private static void Prefix() => TopBarPatch.EndRun();
}
