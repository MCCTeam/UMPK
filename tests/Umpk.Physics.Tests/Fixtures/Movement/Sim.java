import com.mojang.authlib.GameProfile;
import java.lang.reflect.*;
import java.nio.file.*;
import java.util.*;
import java.util.concurrent.atomic.AtomicReference;
import net.minecraft.commands.arguments.blocks.BlockStateParser;
import net.minecraft.core.BlockPos;
import net.minecraft.core.Direction;
import net.minecraft.core.component.DataComponents;
import net.minecraft.core.Holder;
import net.minecraft.core.registries.BuiltInRegistries;
import net.minecraft.core.registries.Registries;
import net.minecraft.resources.Identifier;
import net.minecraft.resources.ResourceKey;
import net.minecraft.server.MinecraftServer;
import net.minecraft.server.level.ServerLevel;
import net.minecraft.tags.BlockTags;
import net.minecraft.util.Mth;
import net.minecraft.world.damagesource.DamageSource;
import net.minecraft.world.effect.*;
import net.minecraft.world.entity.EquipmentSlot;
import net.minecraft.world.entity.Pose;
import net.minecraft.world.entity.ai.attributes.Attributes;
import net.minecraft.world.entity.player.Player;
import net.minecraft.world.item.ItemStack;
import net.minecraft.world.item.Items;
import net.minecraft.world.item.component.UseEffects;
import net.minecraft.world.level.GameType;
import net.minecraft.world.level.Level;
import net.minecraft.world.level.block.Block;
import net.minecraft.world.level.block.LiquidBlock;
import net.minecraft.world.level.block.state.BlockState;
import net.minecraft.world.phys.*;

/** Ticks a vanilla Player through scripted scenarios inside a running server and writes the trajectories. */
public final class Sim {
    static final class Bot extends Player {
        boolean w, s, a, d, jump, sneak, sprint, crouching;
        double landed;
        float useFactor = 1.0F;
        Bot(Level level) { super(level, new GameProfile(UUID.randomUUID(), "sim")); }
        @Override public GameType gameMode() { return GameType.SURVIVAL; }
        // On the server this makes the instance simulate itself, as the client's own player does.
        @Override public boolean isClientAuthoritative() { return false; }
        @Override public boolean hurtServer(ServerLevel level, DamageSource source, float damage) { return false; }
        @Override public boolean causeFallDamage(double distance, float modifier, DamageSource source) { return false; }
        // A landing ends with this reset. Blocks scale the distance that they pass to causeFallDamage, so it is read here.
        @Override public void resetFallDistance() { if (onGround() && fallDistance > 0) landed = fallDistance; super.resetFallDistance(); }
        // A gliding client keeps the glide until the server's answer, also on the ground.
        boolean glides;
        @Override protected boolean canGlide() { return glides; }
        void glide(boolean on) {
            glides = on;
            setItemSlot(EquipmentSlot.CHEST, on ? new ItemStack(Items.ELYTRA) : ItemStack.EMPTY);
            setSharedFlag(7, on);
        }
        // Frost is a server-side speed attribute, not part of the movement step.
        @Override public boolean canFreeze() { return false; }
        @Override public boolean isShiftKeyDown() { return sneak; }
        @Override public boolean isCrouching() { return crouching; }
        void keys(String k) {
            w = k.contains("W"); s = k.contains("S"); a = k.contains("A"); d = k.contains("D");
            jump = k.contains("J"); sprint = k.contains("P"); nextSneak = k.contains("N");
        }
        boolean nextSneak;
        @Override public void aiStep() {
            // The engine applies a held key in the tick it is pressed, so the crouch scaling reads the new key here.
            sneak = nextSneak;
            crouching = !getAbilities().flying && !isSwimming() && canPlayerFitWithinBlocksAndEntitiesWhen(Pose.CROUCHING) && (sneak || !canPlayerFitWithinBlocksAndEntitiesWhen(Pose.STANDING));
            setSprinting(sprint);
            setSpeed((float)getAttributeValue(Attributes.MOVEMENT_SPEED));
            if (isInWater() && sneak && isAffectedByFluids()) goDownInWater();
            if (getAbilities().flying && jump != sneak) addDeltaMovement(new Vec3(0, (jump ? 1 : -1) * getAbilities().getFlyingSpeed() * 3.0F, 0));
            super.aiStep();
        }
        // LocalPlayer.modifyInput, with the speed multiplier of the item that the script puts into use.
        @Override protected void applyInput() {
            Vec2 input = new Vec2((a ? 1 : 0) - (d ? 1 : 0), (w ? 1 : 0) - (s ? 1 : 0)).normalized();
            if (input.lengthSquared() != 0.0F) {
                input = input.scale(0.98F).scale(useFactor);
                if (crouching || isVisuallyCrawling()) input = input.scale((float)getAttributeValue(Attributes.SNEAKING_SPEED));
                float length = input.length();
                if (length > 0.0F) {
                    Vec2 direction = input.scale(1.0F / length);
                    float x = Math.abs(direction.x), z = Math.abs(direction.y), ratio = z > x ? x / z : z / x;
                    input = direction.scale(Math.min(length * Mth.sqrt(1.0F + Mth.square(ratio)), 1.0F));
                }
            }
            xxa = input.x; zza = input.y; jumping = jump;
        }
    }

    static MinecraftServer find(Object root, int depth, Set<Object> seen) throws Exception {
        if (root == null || depth < 0 || !seen.add(root)) return null;
        if (root instanceof MinecraftServer server) return server;
        if (root instanceof AtomicReference<?> reference) return find(reference.get(), depth - 1, seen);
        for (Class<?> c = root.getClass(); c != null && c != Object.class; c = c.getSuperclass())
            for (Field f : c.getDeclaredFields()) {
                if (Modifier.isStatic(f.getModifiers()) || f.getType().isPrimitive()) continue;
                try { f.setAccessible(true); } catch (RuntimeException e) { continue; }
                MinecraftServer found = find(f.get(root), depth - 1, seen);
                if (found != null) return found;
            }
        return null;
    }

    static MinecraftServer server() throws Exception {
        for (int i = 0; i < 1200; i++) {
            for (Thread t : Thread.getAllStackTraces().keySet())
                if (t.getName().equals("Server thread")) {
                    Field holder = Thread.class.getDeclaredField("holder"); holder.setAccessible(true);
                    Object h = holder.get(t);
                    Field task = h.getClass().getDeclaredField("task"); task.setAccessible(true);
                    MinecraftServer found = find(task.get(h), 4, Collections.newSetFromMap(new IdentityHashMap<>()));
                    if (found != null && found.isReady()) return found;
                }
            Thread.sleep(100);
        }
        throw new IllegalStateException("no server");
    }

    static String describe(ServerLevel level, BlockPos pos, String name) {
        BlockState state = level.getBlockState(pos);
        Block block = state.getBlock();
        StringBuilder out = new StringBuilder("block\t").append(name).append('\t').append(block.getFriction()).append('\t').append(block.getSpeedFactor()).append('\t').append(block.getJumpFactor()).append('\t');
        List<String> flags = new ArrayList<>();
        if (state.isAir()) flags.add("air");
        if (block instanceof LiquidBlock) flags.add("fluid"); else if (!state.getFluidState().isEmpty()) flags.add("waterlogged");
        if (state.is(BlockTags.CLIMBABLE)) flags.add("climbable");
        List<AABB> boxes = state.getCollisionShape(level, pos).toAabbs();
        if (!boxes.isEmpty()) flags.add("blocks");
        out.append(String.join(",", flags)).append('\t');
        List<String> shapes = new ArrayList<>();
        for (AABB b : boxes) shapes.add(b.minX + " " + b.minY + " " + b.minZ + " " + b.maxX + " " + b.maxY + " " + b.maxZ);
        out.append(String.join(";", shapes));
        for (Direction.Axis axis : Direction.Axis.values()) {
            List<String> planes = new ArrayList<>();
            for (double plane : state.getCollisionShape(level, pos).getCoords(axis)) planes.add(Double.toString(plane));
            out.append('\t').append(String.join(" ", planes));
        }
        return out.toString();
    }

    static void run(MinecraftServer server, Path input, Path output) throws Exception {
        ServerLevel level = server.overworld();
        List<String> out = new ArrayList<>();
        Map<String, String> blocks = new LinkedHashMap<>();
        Bot bot = null; double startY = 0;
        for (int cx = -3; cx <= 3; cx++) for (int cz = -3; cz <= 3; cz++) level.getChunk(cx, cz);
        boolean skip = false;
        for (String line : Files.readAllLines(input)) {
            if (line.isBlank() || line.startsWith("#")) continue;
            String[] p = line.trim().split("\\s+");
            if (p[0].equals("scenario")) skip = false;
            if (skip) continue;
            switch (p[0]) {
                case "scenario" -> {
                    if (p.length > 2 && server.getServerVersion().compareTo(p[2]) < 0) { skip = true; break; }
                    for (BlockPos pos : BlockPos.betweenClosed(-10, 90, -10, 10, 160, 24)) if (!level.getBlockState(pos).isAir()) level.setBlock(pos, net.minecraft.world.level.block.Blocks.AIR.defaultBlockState(), 2 | 16 | 32 | 256 | 512);
                    bot = new Bot(level);
                    out.add("scenario\t" + p[1]);
                }
                case "fill" -> {
                    BlockState state = BlockStateParser.parseForBlock(level.registryAccess().lookupOrThrow(Registries.BLOCK), p[7], false).blockState();
                    p[7] = BlockStateParser.serialize(state);
                    for (BlockPos pos : BlockPos.betweenClosed(Integer.parseInt(p[1]), Integer.parseInt(p[2]), Integer.parseInt(p[3]), Integer.parseInt(p[4]), Integer.parseInt(p[5]), Integer.parseInt(p[6])))
                        level.setBlock(pos, state, 2 | 16 | 32 | 256 | 512);
                    BlockPos first = new BlockPos(Integer.parseInt(p[1]), Integer.parseInt(p[2]), Integer.parseInt(p[3]));
                    if (!level.getBlockState(first).equals(state)) throw new IllegalStateException(line + " became " + level.getBlockState(first));
                    blocks.putIfAbsent(p[7], describe(level, first, p[7]));
                    out.add(String.join("\t", p));
                }
                case "start" -> {
                    bot.snapTo(Double.parseDouble(p[1]), Double.parseDouble(p[2]), Double.parseDouble(p[3]), Float.parseFloat(p[4]), Float.parseFloat(p[5]));
                    bot.setDeltaMovement(Vec3.ZERO);
                    Field firstTick = net.minecraft.world.entity.Entity.class.getDeclaredField("firstTick"); firstTick.setAccessible(true); firstTick.set(bot, false);
                    out.add(String.join("\t", p));
                }
                case "look" -> { bot.setYRot(Float.parseFloat(p[1])); bot.setXRot(Float.parseFloat(p[2])); out.add(String.join("\t", p)); }
                case "glide" -> { bot.glide(p[1].equals("on")); out.add(String.join("\t", p)); }
                case "fly" -> { bot.getAbilities().mayfly = true; bot.getAbilities().flying = true; out.add("fly"); }
                case "use" -> {
                    UseEffects effects = p[1].equals("-") ? new UseEffects(true, false, 1.0F) : new ItemStack(BuiltInRegistries.ITEM.get(Identifier.parse(p[1])).orElseThrow()).getOrDefault(DataComponents.USE_EFFECTS, UseEffects.DEFAULT);
                    bot.useFactor = effects.speedMultiplier();
                    out.add("use\t" + p[1] + "\t" + effects.speedMultiplier() + "\t" + effects.canSprint());
                }
                case "velocity" -> { bot.setDeltaMovement(new Vec3(Double.parseDouble(p[1]), Double.parseDouble(p[2]), Double.parseDouble(p[3]))); out.add(String.join("\t", p)); }
                case "attribute" -> {
                    bot.getAttribute(BuiltInRegistries.ATTRIBUTE.get(Identifier.parse(p[1])).orElseThrow()).setBaseValue(Double.parseDouble(p[2]));
                    out.add(String.join("\t", p));
                }
                case "effect" -> {
                    Holder<MobEffect> effect = BuiltInRegistries.MOB_EFFECT.get(Identifier.parse(p[1])).orElseThrow();
                    bot.addEffect(new MobEffectInstance(effect, 100000, Integer.parseInt(p[2])));
                    out.add(String.join("\t", p));
                }
                case "ticks" -> {
                    String keys = p.length > 2 ? p[2] : "-";
                    for (int i = 0; i < Integer.parseInt(p[1]); i++) {
                        bot.keys(keys); bot.landed = 0;
                        bot.setOldPosAndRot();
                        bot.tick();
                        Vec3 v = bot.getDeltaMovement();
                        out.add("tick\t" + keys + "\t" + bot.getX() + "\t" + bot.getY() + "\t" + bot.getZ() + "\t" + v.x + "\t" + v.y + "\t" + v.z + "\t" + bot.fallDistance + "\t" + (bot.onGround() ? 1 : 0) + "\t" + (bot.isSwimming() ? 1 : 0) + "\t" + bot.landed);
                    }
                }
                default -> throw new IllegalArgumentException(line);
            }
        }
        List<String> all = new ArrayList<>(blocks.values()); all.addAll(out);
        Files.write(output, all);
        System.out.println("SIM wrote " + all.size() + " lines");
    }

    public static void main(String[] args) throws Exception {
        Path input = Path.of(args[0]).toAbsolutePath(), output = Path.of(args[1]).toAbsolutePath();
        Thread worker = new Thread(() -> {
            MinecraftServer server = null;
            try {
                server = server();
                MinecraftServer target = server;
                target.submit(() -> { try { run(target, input, output); } catch (Throwable t) { System.out.println("SIM FAILED"); t.printStackTrace(System.out); } }).join();
            } catch (Throwable t) { t.printStackTrace(System.out); }
            finally { if (server != null) server.halt(false); else Runtime.getRuntime().halt(1); }
        }, "sim");
        worker.setDaemon(true);
        worker.start();
        net.minecraft.server.Main.main(new String[] {"--nogui"});
    }
}
