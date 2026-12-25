using System;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace AppliedStorage
{
    public class AppliedStorageModSystem : ModSystem
    {
        public const string ModId = "appliedstorage";

        /// <summary>Server settings (ModConfig/appliedstorage.json). Clients keep the defaults.</summary>
        public static ModConfig Config { get; internal set; } = new ModConfig();

        /// <summary>The server's network tracker (null on clients).</summary>
        public static NetworkManager Networks { get; private set; }

        public override void Start(ICoreAPI api)
        {
            base.Start(api);
            api.RegisterItemClass("appliedstorage.StorageCell", typeof(ItemStorageCell));

            api.RegisterBlockClass("appliedstorage.Cable", typeof(BlockCable));
            api.RegisterBlockClass("appliedstorage.NetworkDevice", typeof(BlockNetworkDevice));

            api.RegisterBlockEntityClass("appliedstorage.Controller", typeof(BlockEntityController));
            api.RegisterBlockEntityClass("appliedstorage.Drive", typeof(BlockEntityDrive));
            api.RegisterBlockEntityClass("appliedstorage.Terminal", typeof(BlockEntityTerminal));
            api.RegisterBlockEntityClass("appliedstorage.CraftingTerminal", typeof(BlockEntityCraftingTerminal));
            api.RegisterBlockEntityClass("appliedstorage.SmartCable", typeof(BlockEntitySmartCable));
        }

        public override void StartServerSide(ICoreServerAPI sapi)
        {
            base.StartServerSide(sapi);
            ModConfig config = null;
            bool unreadable = false;
            try
            {
                config = sapi.LoadModConfig<ModConfig>(ModId + ".json");
            }
            catch (Exception e)
            {
                // Leave the file alone: writing the defaults over it would throw away the owner's settings for one typo.
                unreadable = true;
                Mod.Logger.Warning("Could not read ModConfig/{0}.json, using the defaults: {1}", ModId, e.Message);
            }
            if (config == null)
            {
                config = new ModConfig();
            }
            // Always write it back so new settings show up in older files.
            if (!unreadable)
            {
                try { sapi.StoreModConfig(config, ModId + ".json"); } catch (Exception) { }
            }
            Config = config;
            Mod.Logger.Notification("Channel mode: {0}", config.GetMode());

            Networks = new NetworkManager(sapi);

            if (config.SelfTestOnStart)
            {
                Mod.Logger.Notification("SelfTestOnStart is on: the self-test will run once the world is loaded.");
                new SelfTest(sapi, Mod.Logger).Schedule();
            }
        }

        public override void Dispose()
        {
            Config = new ModConfig();
            Networks = null;
            BlockEntitySmartCable.ClearMeshCache();
            base.Dispose();
        }
    }

    public enum ChannelMode { Default, X2, X3, X4, Infinite }

    /// <summary>ModConfig/appliedstorage.json on the server.</summary>
    public class ModConfig
    {
        /// <summary>
        /// Like Applied Energistics 2's "channels" option. Default: a cable carries 8 channels, a dense cable 32, a
        /// controller side 32 and a network without a controller runs at most 8 devices. X2/X3/X4 multiply all of
        /// these; Infinite (or None) switches channels off.
        /// </summary>
        public string ChannelMode { get; set; } = "Default";

        /// <summary>Largest number of blocks (cables and devices) one network may have.</summary>
        public int MaxNetworkSize { get; set; } = 4096;

        /// <summary>Run the self-test after the world loads (only CI turns this on).</summary>
        public bool SelfTestOnStart { get; set; } = false;

        public ChannelMode GetMode()
        {
            {
                string s = (ChannelMode ?? "").Trim().ToLowerInvariant();
                return s switch
                {
                    "x2" => AppliedStorage.ChannelMode.X2,
                    "x3" => AppliedStorage.ChannelMode.X3,
                    "x4" => AppliedStorage.ChannelMode.X4,
                    "infinite" or "none" or "off" or "false" => AppliedStorage.ChannelMode.Infinite,
                    _ => AppliedStorage.ChannelMode.Default,
                };
            }
        }

        /// <summary>Channel multiplier (0 = no channel limits).</summary>
        public int ChannelMultiplier() => GetMode() switch
        {
            AppliedStorage.ChannelMode.X2 => 2,
            AppliedStorage.ChannelMode.X3 => 3,
            AppliedStorage.ChannelMode.X4 => 4,
            AppliedStorage.ChannelMode.Infinite => 0,
            _ => 1,
        };
    }
}
