
using System.Linq;
using Godot;
using Bro_Deal.Networking;
using MegaCrit.Sts2.Core.Nodes.TopBar;
using MegaCrit.Sts2.Core.Runs;

namespace Bro_Deal.UI;

public partial class TradeButton : NTopBarButton
{
    private TradeWindow? _tradeWindow;
    private Label _inviteBadge = null!;
    private bool _consumeEscapeRelease;

    public override void _Ready()
    {
        base._Ready();
        _inviteBadge = GetNode<Label>("Control/InviteBadge");
        TradeManager.TradeUpdated += OnTradeUpdated;
        RefreshInviteBadge();
    }

    public override void _ExitTree()
    {
        TradeManager.TradeUpdated -= OnTradeUpdated;
        _consumeEscapeRelease = false;
        CloseTradeWindow();
        base._ExitTree();
    }

    private void OnTradeUpdated(TradeSession session) => RefreshInviteBadge();

    private void RefreshInviteBadge()
    {
        ulong localId = RunManager.Instance.NetService.NetId;
        _inviteBadge.Visible = TradeManager.ActiveSessions.Values.Any(session =>
            session.PlayerTwoId == localId && !session.Accepted && !session.CancellationPending);
        TooltipText = _inviteBadge.Visible ? "Incoming trade invitation" : "Trade relics";
    }

    public override void _Input(InputEvent inputEvent)
    {
        if (inputEvent is InputEventKey { Keycode: Key.Escape } key)
        {
            if (key.Pressed && !key.Echo)
            {
                _consumeEscapeRelease = IsOpen();
                if (_consumeEscapeRelease)
                    CloseTradeWindow();
            }

            if (_consumeEscapeRelease)
            {
                GetViewport().SetInputAsHandled();
                if (!key.Pressed)
                    _consumeEscapeRelease = false;
                return;
            }
        }
        base._Input(inputEvent);
    }

    internal void CloseTradeWindow()
    {
        if (_tradeWindow != null && GodotObject.IsInstanceValid(_tradeWindow))
        {
            _tradeWindow.Hide();
            _tradeWindow.QueueFree();
        }
        _tradeWindow = null;
    }

    protected override void OnRelease()
    {
        base.OnRelease();

        if (IsOpen() || !TradeManager.IsTradingAllowed())
        {
            CloseTradeWindow();
            return;
        }

        var scene = GD.Load<PackedScene>(
            "res://Bro_DealCode/UI/trade_window.tscn");

        if (scene == null)
        {
            GD.PushError("[Bro_Deal] Could not load trade_window.tscn");
            return;
        }

        _tradeWindow = scene.Instantiate<TradeWindow>();

        // Add it to the scene tree root so it overlays the game UI.
        GetTree().Root.AddChild(_tradeWindow);

        GD.Print("[Bro_Deal] Trade window opened.");
    }

    protected override bool IsOpen()
    {
        return _tradeWindow != null &&
               GodotObject.IsInstanceValid(_tradeWindow);
    }
}
