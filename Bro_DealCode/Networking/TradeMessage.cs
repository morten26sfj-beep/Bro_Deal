
using BaseLib.Abstracts;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;

namespace Bro_Deal.Networking;

public enum TradeMessageType
{
    Invite,
    InviteResponse,
    Offer,
    Confirmation,
    Cancel,
    TradeCompleted,
    PrepareTrade,
    TradeReady
}

public class TradeMessage : ICustomMessage
{
    public TradeMessageType Type { get; set; }
    public ulong SenderPlayerId { get; set; }
    public ulong TargetPlayerId { get; set; }
    public ulong TradeId { get; set; }
    public string RelicId { get; set; } = string.Empty;
    public string OtherRelicId { get; set; } = string.Empty;
    public bool Accepted { get; set; }

    // Only PrepareTrade carries the host's room and ordered participant IDs.
    public RunLocation Location { get; set; }
    public ulong PlayerOneId { get; set; }
    public ulong PlayerTwoId { get; set; }

    public TradeMessage()
    {
    }

    public void Serialize(PacketWriter writer)
    {
        writer.WriteEnum(Type);
        writer.WriteULong(SenderPlayerId);
        writer.WriteULong(TargetPlayerId);
        writer.WriteULong(TradeId);
        writer.WriteString(RelicId);
        writer.WriteString(OtherRelicId);
        writer.WriteBool(Accepted);
        if (Type == TradeMessageType.PrepareTrade)
        {
            writer.Write(Location);
            writer.WriteULong(PlayerOneId);
            writer.WriteULong(PlayerTwoId);
        }
    }

    public void Deserialize(PacketReader reader)
    {
        Type = reader.ReadEnum<TradeMessageType>();
        SenderPlayerId = reader.ReadULong();
        TargetPlayerId = reader.ReadULong();
        TradeId = reader.ReadULong();
        RelicId = reader.ReadString();
        OtherRelicId = reader.ReadString();
        Accepted = reader.ReadBool();
        if (Type == TradeMessageType.PrepareTrade)
        {
            Location = reader.Read<RunLocation>();
            PlayerOneId = reader.ReadULong();
            PlayerTwoId = reader.ReadULong();
        }
    }

    public bool ShouldBroadcast => Type != TradeMessageType.TradeReady;
    public bool ShouldBuffer => true;

    public void HandleMessage(ulong senderId)
    {
        TradeManager.HandleMessage(senderId, this);
    }
}
