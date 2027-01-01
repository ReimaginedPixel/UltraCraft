package dev.killcraft.mc;

import dev.skycraft.link.SkyLink;
import net.minecraft.core.registries.BuiltInRegistries;
import net.minecraft.server.MinecraftServer;
import net.minecraft.server.level.ServerLevel;
import net.minecraft.server.level.ServerPlayer;
import net.minecraft.world.InteractionHand;
import net.minecraft.world.entity.Entity;
import net.minecraft.world.entity.EquipmentSlot;
import net.minecraft.world.entity.LivingEntity;
import net.minecraft.world.entity.Pose;
import net.minecraft.world.entity.player.Inventory;
import net.minecraft.world.item.ItemStack;
import net.minecraft.world.item.Items;
import net.minecraft.world.phys.AABB;

import java.nio.ByteBuffer;
import java.util.Base64;
import java.util.List;
import java.util.Locale;

/**
 * Minecraft's side of a duel (V1 against Steve, src/Duel on the ULTRAKILL side). Killcraft publishes
 * two dead actors while one is on:
 * <ul>
 * <li>ORDERS_ID: the arena's middle (x, y, z), how often its Minecraft half was asked for (yaw) and a
 * kit for this player (height), and whether this player is Steve (width);</li>
 * <li>RIVAL_ID, when the other player is Steve: where they are (x, y, z, yaw, pitch in width), what
 * they hold (height: the item's number), what they're doing (level: the flags below), and whose skin
 * (the name: their account's id in base64).</li>
 * </ul>
 * Steve is shown as a mannequin, Minecraft's own stand-in for a player. What's asked for is done once
 * for every new number. When nothing is published anymore the duel is over, and the player gets back
 * the inventory they came with.
 */
final class Duel {
	static final int ORDERS_ID = 0x3FFFFFE0, RIVAL_ID = 0x3FFFFFE1;
	private static final int SNEAKING = 8, BLOCKING = 16, GLIDING = 32, DEAD = 64, ATTACKING = 128;
	private static final int OVER_AFTER = 60; // ticks without a word

	private static boolean active, attacking;
	private static int quiet, arenaDone, kitDone;
	private static String skin = "";
	private static double atX, atY, atZ;

	private static ItemStack[] kept;
	private static String keptMode;

	private Duel() {
	}

	static void tick(ServerPlayer player, int ticks, List<SkyLink.Actor> actors) {
		SkyLink.Actor orders = null, rival = null;
		for (SkyLink.Actor a : actors) {
			if (a.formId() == ORDERS_ID) {
				orders = a;
			} else if (a.formId() == RIVAL_ID) {
				rival = a;
			}
		}
		if (orders == null) {
			if (active && ++quiet > OVER_AFTER) {
				end(player);
			}
			return;
		}
		quiet = 0;
		int arena = Math.round(orders.yaw()), kit = Math.round(orders.height());
		if (!active) {
			active = true;
			arenaDone = arena; // (asked for again until it's there)
			kitDone = kit;
		}
		atX = orders.x();
		atY = orders.y();
		atZ = orders.z();
		ServerLevel level = (ServerLevel) player.level();
		MinecraftServer server = level.getServer();
		if (arena != arenaDone) {
			arenaDone = arena;
			run(server, "execute in minecraft:overworld positioned " + Math.round(atX) + " " + Math.round(atY) + " " + Math.round(atZ)
				+ " run function killcraft:duel/arena");
		}
		// (A Steve who died has to be back first.)
		if (kit != kitDone && player.isAlive()) {
			kitDone = kit;
			if (orders.width() > 0.5F) {
				keep(player);
				run(server, "execute as " + player.getStringUUID() + " at @s run function killcraft:duel/steve_kit");
			}
		}
		if (ticks % 2 == 0) {
			Link.push(Killcraft.EV_DUEL_SELF, (player.getHealth() + player.getAbsorptionAmount()) / player.getMaxHealth(),
				BuiltInRegistries.ITEM.getId(player.getMainHandItem().getItem()), 0, 0,
				(player.isBlocking() ? 1 : 0) | (player.isFallFlying() ? 2 : 0));
		}
		showRival(server, level, player, ticks, rival);
	}

	/** Minecraft is closing in the middle of a duel: the player is saved with their own things. */
	static void stopping(MinecraftServer server) {
		if (active) {
			for (ServerPlayer player : server.getPlayerList().getPlayers()) {
				end(player);
			}
		}
	}

	private static void run(MinecraftServer server, String command) {
		server.getCommands().performPrefixedCommand(server.createCommandSourceStack().withSuppressedOutput(), command);
	}

	// ---- the other player's Steve ----------------------------------------------------------------------

	private static List<Entity> mannequins(ServerLevel level, ServerPlayer player) {
		return level.getEntities(player, new AABB(atX - 80.0, atY - 40.0, atZ - 80.0, atX + 80.0, atY + 80.0, atZ + 80.0),
			e -> BuiltInRegistries.ENTITY_TYPE.getKey(e.getType()).getPath().equals("mannequin"));
	}

	private static void showRival(MinecraftServer server, ServerLevel level, ServerPlayer player, int ticks, SkyLink.Actor rival) {
		int flags = rival == null ? DEAD : rival.level();
		LivingEntity steve = null;
		for (Entity e : mannequins(level, player)) {
			if (steve == null && (flags & DEAD) == 0 && skin.equals(rival.name()) && e instanceof LivingEntity living && e.isAlive()) {
				steve = living;
			} else {
				e.discard();
			}
		}
		if ((flags & DEAD) != 0) {
			return;
		}
		if (steve == null) {
			// (Not every tick, should it not work in this version.)
			if (ticks % 10 == 0) {
				skin = rival.name();
				run(server, String.format(Locale.ROOT, "execute in minecraft:overworld run summon minecraft:mannequin %.2f %.2f %.2f %s",
					rival.x(), rival.y(), rival.z(), "{immovable:true,hide_description:true,Invulnerable:true,NoGravity:true,Silent:true" + profile(skin)
						+ ",equipment:{head:{id:\"minecraft:diamond_helmet\"},chest:{id:\"minecraft:diamond_chestplate\"},"
						+ "legs:{id:\"minecraft:diamond_leggings\"},feet:{id:\"minecraft:diamond_boots\"},offhand:{id:\"minecraft:shield\"}}}"));
			}
			return;
		}
		steve.setPos(rival.x(), rival.y(), rival.z());
		steve.setYRot(rival.yaw());
		steve.setYHeadRot(rival.yaw());
		steve.setXRot(rival.width());

		boolean gliding = (flags & GLIDING) != 0;
		steve.setPose(gliding ? Pose.FALL_FLYING : (flags & SNEAKING) != 0 ? Pose.CROUCHING : Pose.STANDING);
		if (steve.getItemBySlot(EquipmentSlot.CHEST).is(Items.ELYTRA) != gliding) {
			steve.setItemSlot(EquipmentSlot.CHEST, new ItemStack(gliding ? Items.ELYTRA : Items.DIAMOND_CHESTPLATE));
		}
		int held = Math.round(rival.height());
		if (held >= 0 && BuiltInRegistries.ITEM.getId(steve.getMainHandItem().getItem()) != held) {
			steve.setItemSlot(EquipmentSlot.MAINHAND, new ItemStack(BuiltInRegistries.ITEM.byId(held)));
		}
		boolean blocking = (flags & BLOCKING) != 0;
		if (blocking && !steve.isUsingItem()) {
			steve.startUsingItem(InteractionHand.OFF_HAND);
		} else if (!blocking && steve.isUsingItem()) {
			steve.stopUsingItem();
		}
		boolean attacks = (flags & ATTACKING) != 0;
		if (attacks && !attacking) {
			steve.swing(InteractionHand.MAIN_HAND);
		}
		attacking = attacks;
		if (ticks % 10 == 0) {
			Link.push(Killcraft.EV_DUEL_RIVAL, 0, 0, 0, 0, 0);
		}
	}

	/** The account's id (16 bytes in base64) as the mannequin's profile; nothing without one (the default skin). */
	static String profile(String name) {
		try {
			byte[] id = Base64.getUrlDecoder().decode(name);
			if (id.length == 16) {
				ByteBuffer b = ByteBuffer.wrap(id);
				return ",profile:{id:[I;" + b.getInt() + "," + b.getInt() + "," + b.getInt() + "," + b.getInt() + "]}";
			}
		} catch (IllegalArgumentException e) {
			// (not an id)
		}
		return "";
	}

	// ---- this player's own things -----------------------------------------------------------------------

	private static void keep(ServerPlayer player) {
		if (kept != null) {
			return;
		}
		Inventory inventory = player.getInventory();
		kept = new ItemStack[inventory.getContainerSize()];
		for (int i = 0; i < kept.length; i++) {
			kept[i] = inventory.getItem(i).copy();
		}
		keptMode = player.isCreative() ? "creative" : player.isSpectator() ? "spectator" : "survival";
	}

	private static void end(ServerPlayer player) {
		active = false;
		quiet = 0;
		ServerLevel level = (ServerLevel) player.level();
		for (Entity e : mannequins(level, player)) {
			e.discard();
		}
		skin = "";
		if (kept == null) {
			return;
		}
		Inventory inventory = player.getInventory();
		for (int i = 0; i < inventory.getContainerSize(); i++) {
			inventory.setItem(i, i < kept.length ? kept[i] : ItemStack.EMPTY);
		}
		kept = null;
		run(level.getServer(), "effect clear " + player.getStringUUID());
		run(level.getServer(), "gamemode " + keptMode + " " + player.getStringUUID());
		Killcraft.LOG.info("the duel is over: the player has their own inventory back");
	}
}
