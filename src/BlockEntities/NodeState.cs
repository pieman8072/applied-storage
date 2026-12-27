using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AppliedStorage
{
    public enum NetStatus { NoNetwork = 0, Online = 1, NoChannel = 2 }

    /// <summary>What a network block shows about its network; worked out on the server and synced in the block entity tree.</summary>
    public class NodeState
    {
        public NetStatus Status;
        public int Channels, Devices, Offline;
        public int Mode;
        public bool HasController;

        public static NodeState From(StorageNetwork net, BlockPos pos, bool isDevice)
        {
            var s = new NodeState();
            if (net == null) return s;
            s.Status = !isDevice || net.IsOnline(pos) ? NetStatus.Online : NetStatus.NoChannel;
            s.Channels = net.ChannelsUsed;
            s.Devices = net.DeviceCount;
            s.Offline = net.OfflineCount;
            s.Mode = (int)net.Mode;
            s.HasController = net.Controllers.Count > 0;
            return s;
        }

        public bool SameAs(NodeState o) => o != null && o.Status == Status && o.Channels == Channels && o.Devices == Devices
            && o.Offline == Offline && o.Mode == Mode && o.HasController == HasController;

        public void ToTree(ITreeAttribute tree)
        {
            tree.SetInt("netStatus", (int)Status);
            tree.SetInt("netChannels", Channels);
            tree.SetInt("netDevices", Devices);
            tree.SetInt("netOffline", Offline);
            tree.SetInt("netMode", Mode);
            tree.SetBool("netCtrl", HasController);
        }

        public void FromTree(ITreeAttribute tree)
        {
            Status = (NetStatus)tree.GetInt("netStatus");
            Channels = tree.GetInt("netChannels");
            Devices = tree.GetInt("netDevices");
            Offline = tree.GetInt("netOffline");
            Mode = tree.GetInt("netMode");
            HasController = tree.GetBool("netCtrl");
        }

        public void AppendInfo(StringBuilder dsc, bool detailed)
        {
            switch (Status)
            {
                case NetStatus.NoNetwork: dsc.AppendLine(Lang.Get("appliedstorage:info-nonetwork")); return;
                case NetStatus.Online: dsc.AppendLine(Lang.Get("appliedstorage:info-online")); break;
                case NetStatus.NoChannel: dsc.AppendLine(Lang.Get("appliedstorage:info-nochannel")); break;
            }
            if (!detailed && Status == NetStatus.Online) return;
            dsc.AppendLine(Lang.Get("appliedstorage:info-channels", Channels, Devices));
            if (Offline > 0) dsc.AppendLine(Lang.Get("appliedstorage:info-channels-offline", Offline));
            int m = Mode switch { 1 => 2, 2 => 3, 3 => 4, 4 => 0, _ => 1 };
            if (!HasController && m > 0) dsc.AppendLine(Lang.Get("appliedstorage:info-nocontroller", 8 * m));
            dsc.AppendLine(Lang.Get("appliedstorage:info-channelmode", ((ChannelMode)Mode).ToString()));
        }
    }

    /// <summary>Shared plumbing: register with the network manager and keep <see cref="NodeState"/> in sync.</summary>
    internal static class NodeHelper
    {
        public static void Register(ICoreAPI api, INetworkNode node)
        {
            if (api.Side == EnumAppSide.Server) AppliedStorageModSystem.Networks?.Register(node);
        }

        public static void Unregister(ICoreAPI api, INetworkNode node)
        {
            if (api?.Side == EnumAppSide.Server) AppliedStorageModSystem.Networks?.Unregister(node);
        }

        public static StorageNetwork NetworkAt(ICoreAPI api, BlockPos pos)
        {
            return api is ICoreServerAPI ? AppliedStorageModSystem.Networks?.GetNetwork(pos) : null;
        }
    }

    /// <summary>
    /// Sends the slots of a drive or terminal to a player who opens it. The game itself sends nothing then, only changes
    /// made while the player has it open, so anything somebody else did in between would be missing.
    /// </summary>
    internal static class SlotSync
    {
        public const int PacketSlots = 7101;

        public static void Send(ICoreAPI api, IPlayer player, BlockPos pos, InventoryBase inv)
        {
            if (api is not ICoreServerAPI sapi || player is not IServerPlayer sp) return;
            sapi.Network.SendBlockEntityPacket(sp, pos, PacketSlots, ToBytes(inv));
        }

        public static byte[] ToBytes(InventoryBase inv)
        {
            var tree = new TreeAttribute();
            inv.ToTreeAttributes(tree);
            return tree.ToBytes();
        }

        public static void Read(InventoryBase inv, byte[] data)
        {
            inv.FromTreeAttributes(TreeAttribute.CreateFromBytes(data));
            for (int i = 0; i < inv.Count; i++) inv.MarkSlotDirty(i); // redraws the numbers on the slots
        }
    }
}
