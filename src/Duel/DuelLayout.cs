using System.Collections.Generic;
using System.Text;

namespace Killcraft.Duels
{
    // The duel arena, once: the same obstacles on both halves, mirrored across the middle, so neither
    // side has better ground. V1's half (x below 0) is built by DuelArena out of ULTRAKILL's own materials,
    // Steve's half (x from 0 up) by Minecraft out of its own blocks (ArenaFunction, in the data pack).
    // In blocks from the arena's middle: Out is how far from the middle line, Y up from the floor's top,
    // Z along it. No Unity.
    internal static class DuelLayout
    {
        public enum Part
        {
            Floor, Wall, Structure, Trim, Platform,
        }

        public readonly struct Piece
        {
            public readonly Part Part;
            public readonly int Out0, Y0, Z0, Out1, Y1, Z1;  // from (included) to (not included)

            public Piece(Part part, int out0, int y0, int z0, int out1, int y1, int z1)
            {
                Part = part;
                Out0 = out0;
                Y0 = y0;
                Z0 = z0;
                Out1 = out1;
                Y1 = y1;
                Z1 = z1;
            }
        }

        public const int HalfLength = 24, HalfWidth = 16, WallHeight = 12, Lid = 36;
        public const int SpawnOut = 17, SpawnZ = -7;

        // Where the middle is in the sandbox's world: far off to the side, and up where Minecraft's
        // world has room over and under it.
        public const int CenterX = 1000, CenterY = 100, CenterZ = 0;

        public static readonly Piece[] Half = Build();

        private static Piece[] Build()
        {
            const int l = HalfLength, w = HalfWidth, h = WallHeight;
            var p = new List<Piece>
            {
                new Piece(Part.Floor, 0, -1, -w, l, 0, w),
                new Piece(Part.Wall, l, -1, -w - 1, l + 1, h, w + 1),
                new Piece(Part.Wall, 0, -1, -w - 1, l, h, -w),
                new Piece(Part.Wall, 0, -1, w, l, h, w + 1),
                // the middle pillar, half of it on each side
                new Piece(Part.Trim, 0, 0, -1, 1, 8, 1),
                // cover either side of the middle
                new Piece(Part.Structure, 6, 0, -8, 8, 5, -6),
                new Piece(Part.Structure, 6, 0, 6, 8, 5, 8),
                new Piece(Part.Structure, 11, 0, -2, 12, 2, 3),
                // the corner tower, with steps up to it
                new Piece(Part.Structure, 18, 0, -16, 24, 6, -10),
                // the balcony in the other corner, on a post
                new Piece(Part.Platform, 18, 5, 8, 24, 6, 16),
                new Piece(Part.Trim, 18, 0, 8, 19, 5, 9),
                // up high over the middle of the half: where a mace wants to fall from
                new Piece(Part.Platform, 10, 10, -3, 14, 11, 3),
            };
            for (int i = 0; i < 5; i++)
            {
                p.Add(new Piece(Part.Platform, 13 + i, 0, -16, 14 + i, i + 1, -13));
                p.Add(new Piece(Part.Platform, 20, 0, 3 + i, 23, i + 1, 4 + i));
            }
            return p.ToArray();
        }

        private static string BlockOf(Part part) => part switch
        {
            Part.Floor => "minecraft:grass_block",
            Part.Wall => "minecraft:stone_bricks",
            Part.Structure => "minecraft:cobblestone",
            Part.Trim => "minecraft:oak_log",
            _ => "minecraft:oak_planks",
        };

        // Small things on Minecraft's half that only look nice or give light: nothing to stand behind.
        private static readonly (string Block, int Out, int Y, int Z)[] Details =
        {
            ("minecraft:lantern", 6, 5, -8), ("minecraft:lantern", 7, 5, 7), ("minecraft:lantern", 23, 6, -16),
            ("minecraft:lantern", 23, 6, 15), ("minecraft:lantern", 11, 2, -2), ("minecraft:lantern", 10, 11, -3),
            ("minecraft:lantern", 13, 11, 2), ("minecraft:short_grass", 15, 0, 9), ("minecraft:short_grass", 9, 0, 12),
            ("minecraft:short_grass", 4, 0, -12), ("minecraft:short_grass", 16, 0, 2), ("minecraft:poppy", 14, 0, 11),
            ("minecraft:dandelion", 3, 0, 10), ("minecraft:cornflower", 9, 0, -11),
        };

        // Minecraft's half as a data pack function, run at the arena's middle (the floor's top). Safe to
        // run again: it ends up the same.
        public static string ArenaFunction()
        {
            var f = new StringBuilder();
            f.Append("kill @e[type=minecraft:item,distance=..60]\n");
            f.Append("kill @e[type=minecraft:arrow,distance=..60]\n");
            f.Append($"fill ~ ~ ~{-HalfWidth} ~{HalfLength - 1} ~{WallHeight + 6} ~{HalfWidth - 1} minecraft:air\n");
            foreach (Piece p in Half)
            {
                // (Dirt under the grass: nothing digs here, but it's the arena's edge seen from below.)
                f.Append($"fill ~{p.Out0} ~{p.Y0} ~{p.Z0} ~{p.Out1 - 1} ~{p.Y1 - 1} ~{p.Z1 - 1} {BlockOf(p.Part)}\n");
            }
            foreach (var (block, o, y, z) in Details)
            {
                f.Append($"setblock ~{o} ~{y} ~{z} {block}\n");
            }
            return f.ToString();
        }

        // Steve's kit for a round, and healed: run as the player. Adventure mode, because the two
        // Minecrafts don't share blocks: what one digs or builds the other wouldn't see.
        public static string KitFunction() =>
            "gamemode adventure @s\n" +
            "clear @s\n" +
            "effect clear @s\n" +
            "kill @e[type=minecraft:item,distance=..60]\n" +
            "item replace entity @s hotbar.0 with minecraft:mace[enchantments={density:2,wind_burst:1},unbreakable={}]\n" +
            "item replace entity @s hotbar.1 with minecraft:diamond_sword[enchantments={sharpness:3},unbreakable={}]\n" +
            "item replace entity @s hotbar.2 with minecraft:bow[enchantments={power:3,infinity:1},unbreakable={}]\n" +
            "item replace entity @s hotbar.3 with minecraft:wind_charge 64\n" +
            "item replace entity @s hotbar.4 with minecraft:ender_pearl 16\n" +
            "item replace entity @s hotbar.5 with minecraft:golden_apple 5\n" +
            "item replace entity @s hotbar.6 with minecraft:trident[enchantments={loyalty:3},unbreakable={}]\n" +
            "item replace entity @s hotbar.7 with minecraft:firework_rocket 8\n" +
            "item replace entity @s hotbar.8 with minecraft:elytra[unbreakable={}]\n" +
            "item replace entity @s inventory.0 with minecraft:arrow 1\n" +
            "item replace entity @s armor.head with minecraft:diamond_helmet[enchantments={protection:2},unbreakable={}]\n" +
            "item replace entity @s armor.chest with minecraft:diamond_chestplate[enchantments={protection:2},unbreakable={}]\n" +
            "item replace entity @s armor.legs with minecraft:diamond_leggings[enchantments={protection:2},unbreakable={}]\n" +
            "item replace entity @s armor.feet with minecraft:diamond_boots[enchantments={protection:2,feather_falling:4},unbreakable={}]\n" +
            "item replace entity @s weapon.offhand with minecraft:shield[unbreakable={}]\n" +
            "effect give @s minecraft:instant_health 1 10 true\n" +
            "effect give @s minecraft:saturation 1 20 true\n" +
            // (Until the round starts: the countdown.)
            "effect give @s minecraft:resistance 3 4 true\n";
    }
}
