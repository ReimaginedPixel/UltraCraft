using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Killcraft
{
    // (Killcraft's plugin id, a newer version: BepInEx loads ULTRA-CRAFT instead of a Killcraft left installed,
    // and the settings stay in dev.killcraft.cfg.)
    [BepInPlugin("dev.killcraft", "UltraCraft", "2.1.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        internal static ConfigEntry<float> UnitsPerBlock;
        internal static ConfigEntry<float> DamageToUltrakill;
        internal static ConfigEntry<float> DamageToMinecraft;
        internal static ConfigEntry<bool> StartMinecraft;
        internal static ConfigEntry<string> LauncherPath;
        internal static ConfigEntry<string> LauncherArgs;
        internal static ConfigEntry<bool> Diagnostics;
        internal static ConfigEntry<float> BlockBrightness;
        internal static ConfigEntry<int> TntFuseTicks;
        internal static ConfigEntry<bool> DigIntoLevels;
        internal static ConfigEntry<bool> FreshWorld;
        internal static ConfigEntry<string> ToggleKey;
        internal static ConfigEntry<string> BuildKey;
        internal static ConfigEntry<string> MenuKey;
        internal static ConfigEntry<string> StartMode;
        internal static ConfigEntry<bool> MinecraftStyle;
        internal static ConfigEntry<bool> UltrakillLight;
        internal static ConfigEntry<float> LightDarkest;
        internal static ConfigEntry<float> LightStrength;
        internal static ConfigEntry<bool> MobsFightEnemies;
        internal static ConfigEntry<bool> AlwaysThorns;
        internal static ConfigEntry<bool> MobsAttackYouInLevels;
        internal static ConfigEntry<int> NetherEnemies;
        internal static ConfigEntry<bool> NetherMiniBosses;
        internal static ConfigEntry<string> DiscordAppId;
        // Killcraft's application on Discord's developer portal (public; not a secret).
        internal const string KillcraftDiscordApp = "1557101551343112355";
        internal static ConfigEntry<bool> DamageByDifficulty;
        internal static ConfigEntry<float> BossDamage;
        internal static ConfigEntry<bool> BossesPierceArmour;
        internal static ConfigEntry<string> DuelKey;
        internal static ConfigEntry<string> DuelAddress;
        internal static ConfigEntry<int> DuelFirstTo;
        internal static ConfigEntry<bool> DuelSwapEachRound;
        internal static ConfigEntry<float> DuelV1Damage;
        internal static ConfigEntry<float> DuelSteveDamage;
        internal static ConfigEntry<float> DuelMaxHit;
        internal static ConfigEntry<float> DuelHeal;
        internal static ConfigEntry<float> DuelHealNear;
        internal static ConfigEntry<float> DuelHealFar;

        private void Awake()
        {
            Log = Logger;
            UnitsPerBlock = Config.Bind("World", "UnitsPerBlock", 2.0f,
                "ULTRAKILL units per Minecraft block. 2 makes the Minecraft player (1.8 blocks) about V1's height (3.5 units).");
            DamageToUltrakill = Config.Bind("Combat", "DamageToUltrakill", 0.3f,
                "ULTRAKILL damage per point of Minecraft damage dealt to an enemy (a diamond sword hit is 7; a Filth has 0.5 health, a Swordsmachine 30).");
            DamageToMinecraft = Config.Bind("Combat", "DamageToMinecraft", 1.0f,
                "Multiplier on ULTRAKILL damage before it is sent to Minecraft, which divides it by 5 (ULTRAKILL's 100 health = Minecraft's 20).");
            DamageByDifficulty = Config.Bind("Combat", "DamageByDifficulty", true,
                "Enemies hit harder on harder ULTRAKILL difficulties: Harmless x0.5, Lenient x0.75, Standard x1, Violent x1.5, Brutal x2, UKMD x2.5.");
            BossDamage = Config.Bind("Combat", "BossDamage", 1.5f,
                "Extra multiplier on the damage bosses (V2, Gabriel, the Primes, ...) do to you.");
            BossesPierceArmour = Config.Bind("Combat", "BossesPierceArmour", true,
                "Bosses' hits go through Minecraft armour (Protection enchantments still count). A raised shield still blocks them.");
            StartMinecraft = Config.Bind("Minecraft", "StartWithUltrakill", true,
                "Start Minecraft (hidden) when ULTRAKILL starts. Off: start the SkyCraft Prism instance yourself.");
            LauncherPath = Config.Bind("Minecraft", "Launcher", "",
                "Empty: SkyCraft's bundled portable Prism Launcher (SkyCraft-Minecraft.zip next to this plugin). Or the full path of your own launcher.");
            LauncherArgs = Config.Bind("Minecraft", "Arguments", "--launch SkyCraft", "Arguments for the launcher.");
            BlockBrightness = Config.Bind("World", "BlockBrightness", 1.0f,
                "Brightness of Minecraft blocks drawn in ULTRAKILL (1 = Minecraft's daylight look; lower it for dark levels).");
            TntFuseTicks = Config.Bind("Minecraft", "TntFuseTicks", 40,
                "How long lit TNT burns before it blows, in Minecraft ticks (20 a second; Minecraft's own is 80). Applied when Minecraft starts.");
            DigIntoLevels = Config.Bind("Minecraft", "DigIntoLevels", false,
                "Let explosions and pickaxes dig holes into ULTRAKILL's level geometry (SkyCraft's 'destruction'). ULTRAKILL can't show those holes, " +
                "so they leave Minecraft blocks hanging in the air. Applied when Minecraft starts.");
            FreshWorld = Config.Bind("Minecraft", "FreshWorldEachLaunch", true,
                "Start every session with a fresh Minecraft world: blocks you placed, dropped items and holes are gone, and your inventory is " +
                "the starting kit again (weapons, armour, building blocks, TNT). Off: everything stays from one session to the next.");
            MobsFightEnemies = Config.Bind("Minecraft", "MobsFightEnemies", true,
                "Minecraft mobs (spawn eggs: zombies, skeletons, iron golems, wolves, creepers, ...) go after ULTRAKILL's enemies near them, " +
                "and their hits hurt the enemies. Applied when Minecraft starts.");
            AlwaysThorns = Config.Bind("Minecraft", "AlwaysThorns", true,
                "Thorns armour hits back every time an enemy hurts you (Minecraft's own: 15% a level). Applied when Minecraft starts.");
            MobsAttackYouInLevels = Config.Bind("Minecraft", "MobsAttackYouInLevels", false,
                "Minecraft mobs (zombies, skeletons, creepers, ...) attack you in ULTRAKILL's levels too. Off: they're on your side there " +
                "and only fight ULTRAKILL's enemies; in the Nether they always attack you. Applied when Minecraft starts.");
            NetherEnemies = Config.Bind("Minecraft", "NetherEnemies", 6,
                "How many ULTRAKILL enemies are around you at a time in the Nether (filth, strays, drones, schisms, soldiers, ... no bosses). 0: none.");
            NetherMiniBosses = Config.Bind("Minecraft", "NetherMiniBosses", true,
                "Now and then one of ULTRAKILL's mini-bosses turns up in the Nether too (a Swordsmachine, Cerberus, Mindflayer, Hideous Mass, " +
                "Ferryman, Gutterman or Guttertank), one at a time, with a boss bar.");
            DiscordAppId = Config.Bind("Discord", "ApplicationId", "",
                "Your Discord status while playing. Empty: Killcraft's. Or another Discord application's id; skycraft: SkyCraft's own status; 0: none. Applied when Minecraft starts.");
            ToggleKey = Config.Bind("Controls", "ToggleMinecraft", "F9",
                "Key that opens the mode menu: Hybrid (ULTRAKILL's guns, movement and style, plus Minecraft's blocks with the build key), " +
                "Minecraft (Minecraft's player has V1) and ULTRAKILL (plain ULTRAKILL; Minecraft's player waits). A Unity Input System key name, e.g. F9, F10, Backquote.");
            BuildKey = Config.Bind("Controls", "BuildKey", "X",
                "Hybrid mode: key that puts ULTRAKILL's guns away and takes out Minecraft's hotbar (blocks, TNT, swords, bows, ...), and back. " +
                "While building, the mouse buttons, the wheel, 1-9, E, Q and F are Minecraft's; you still move, dash, slide and jump like V1.");
            MenuKey = Config.Bind("Controls", "MinecraftMenuKey", "O",
                "Key that opens Minecraft's menu: Options, Controls, Key Binds (Minecraft's own key binds are kept between sessions). " +
                "Works in Minecraft and Hybrid mode. Esc is always ULTRAKILL's pause menu.");
            StartMode = Config.Bind("Controls", "StartMode", "Hybrid",
                "The mode a session starts in: Hybrid, Minecraft or Ultrakill.");
            MinecraftStyle = Config.Bind("Combat", "MinecraftStyle", true,
                "Kills with Minecraft's weapons, fire and mobs get an extra Minecraft bonus on ULTRAKILL's style meter (+MINECRAFTED, +ARROWED, +SMELTED, +CRITICAL HIT, ...).");
            UltrakillLight = Config.Bind("Lighting", "UltrakillLightOnMinecraft", true,
                "ULTRAKILL's lights shine on what Minecraft draws: your hand and held item, your player in third person (F5), mobs and " +
                "dropped items. Coloured rooms tint them, they get darker in the dark, and muzzle flashes and explosions light them up, as on V1's arm.");
            LightDarkest = Config.Bind("Lighting", "Darkest", 0.35f,
                "How dark Minecraft's hand, player and mobs get with no ULTRAKILL light on them (0 black, 1 never darker).");
            LightStrength = Config.Bind("Lighting", "Strength", 1.0f,
                "How strongly ULTRAKILL's light counts: higher reaches full brightness under dimmer lights.");
            DuelKey = Config.Bind("Duel", "DuelKey", "F10",
                "Key that opens the duel menu (V1 against Steve, with a friend): in a level, or on ULTRAKILL's main menu. A Unity Input System key name.");
            DuelFirstTo = Config.Bind("Duel", "FirstTo", 5,
                new ConfigDescription("Rounds to win a match. The host's counts.", new AcceptableValueRange<int>(1, 50)));
            DuelSwapEachRound = Config.Bind("Duel", "SwapEachRound", false,
                "Swap who is V1 and who is Steve after every round (not after a draw). Off: you swap in the menu, before a match. The host's counts.");
            DuelV1Damage = Config.Bind("Duel", "V1Damage", 18f,
                "How hard V1's weapons hit Steve, for one revolver shot's worth of ULTRAKILL damage, before armour (5 is half a heart). Steve's own setting counts when Steve is hit: agree on one.");
            DuelSteveDamage = Config.Bind("Duel", "SteveDamage", 3.5f,
                "How much of V1's 100 health each point of Minecraft damage takes (a diamond sword does 7). V1's own setting counts when V1 is hit: agree on one.");
            DuelMaxHit = Config.Bind("Duel", "MaxHitOnV1", 90f,
                "The most one of Steve's hits takes off V1, however high the mace falls from. 100 or more: a mace from high up kills at once.");
            DuelHeal = Config.Bind("Duel", "V1Heal", 10f,
                "How much V1 heals off Steve's blood for one revolver shot's worth of damage, when it's close.");
            DuelHealNear = Config.Bind("Duel", "V1HealFullWithin", 6f, "V1 heals all of that within so many blocks of Steve...");
            DuelHealFar = Config.Bind("Duel", "V1HealNoneBeyond", 14f, "... and nothing from this many on (less and less in between).");
            DuelAddress = Config.Bind("Duel", "LastAddress", "",
                "The address last joined directly (without Steam). With a port behind it (:12345), hosting directly uses that port too.");
            Diagnostics = Config.Bind("Debug", "Diagnostics", false, "Extra logging (collision sources, timings).");

            var harmony = new Harmony("dev.ultracraft");
            harmony.PatchAll(typeof(Plugin).Assembly);
            Duels.DuelPatches.Apply(harmony);

            EnsureHost();
            // ULTRAKILL's scene loader disables every script that isn't in the DontDestroyOnLoad
            // scene, and objects made this early aren't always moved there: re-check on every load.
            SceneManager.sceneLoaded += (_, __) => EnsureHost();

            if (!Link.Create())
            {
                Log.LogError("Killcraft can't create its shared memory; Minecraft won't connect");
                return;
            }
            if (StartMinecraft.Value)
            {
                Launcher.StartMinecraft();
            }
        }

        private static Host host;

        private static void EnsureHost()
        {
            if (host == null)
            {
                var go = new GameObject("Killcraft");
                go.hideFlags = HideFlags.HideInHierarchy;
                host = go.AddComponent<Host>();
            }
            if (host.gameObject.scene.name != "DontDestroyOnLoad")
            {
                DontDestroyOnLoad(host.gameObject);
            }
            if (!host.enabled)
            {
                Log.LogInfo("host script was disabled by a scene load; re-enabling it");
                host.enabled = true;
            }
        }
    }
}
