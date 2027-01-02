import java.lang.reflect.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;

/** Writes a client-side Level whose blocks come from VehicleRecorder, and a local player. All movement stays in the vanilla classes. Queries the recorder does not answer throw. Arguments: mappings-or-none, output directory. */
public final class VehicleWorldSource {
    static final String LEVEL = "net.minecraft.world.level.Level", POS = "net.minecraft.core.BlockPos", ENTITY = "net.minecraft.world.entity.Entity", BOX = "net.minecraft.world.phys.AABB";
    static final String[] OWNERS = {LEVEL, "net.minecraft.world.level.LevelAccessor", "net.minecraft.world.level.LevelReader", "net.minecraft.world.level.LevelHeightAccessor", "net.minecraft.world.level.BlockGetter", "net.minecraft.world.level.CollisionGetter", "net.minecraft.world.level.CommonLevelAccessor", "net.minecraft.world.level.EntityGetter"};
    static final String[][] QUERIES = {
        {"enabledFeatures", ""}, {"getDifficulty", ""}, {"getRandom", ""}, {"getWorldBorder", ""}, {"registryAccess", ""}, {"dimensionType", ""}, {"dimensionTypeRegistration", ""}, {"dimension", ""}, {"getLevelData", ""}, {"getGameRules", ""}, {"getMinY", ""}, {"getHeight", ""}, {"getSeaLevel", ""}, {"getMinBuildHeight", ""}, {"getMaxBuildHeight", ""}, {"getNextEntityId", ""}, {"getProfiler", ""}, {"getSharedSpawnPos", ""}, {"getGameTime", ""}, {"getDayTime", ""}, {"getScoreboard", ""}, {"players", ""}, {"environmentAttributes", ""},
        {"getBlockState", POS}, {"getFluidState", POS}, {"getBlockEntity", POS}, {"getBiome", POS}, {"isLoaded", POS}, {"isRainingAt", POS}, {"hasChunk", "int,int"}, {"getChunkForCollisions", "int,int"}, {"getEntity", "int"},
        {"getChunk", "int,int,net.minecraft.world.level.chunk.ChunkStatus,boolean"}, {"getChunk", "int,int,net.minecraft.world.level.chunk.status.ChunkStatus,boolean"},
        {"containsAnyLiquid", BOX},
        {"getEntities", ENTITY + "," + BOX + ",java.util.function.Predicate"}, {"getEntities", "net.minecraft.world.level.entity.EntityTypeTest," + BOX + ",java.util.function.Predicate"},
    };

    static String signature(Method method) { return EntityWorldSource.signature(method); }

    static String boxed(Class<?> type) {
        if (type == int.class) return "java.lang.Integer";
        if (type == long.class) return "java.lang.Long";
        if (type == float.class) return "java.lang.Float";
        return type == boolean.class ? "java.lang.Boolean" : EntityWorldSource.type(type);
    }

    static Map<String, Method> inherited(Class<?> owner) {
        Map<String, Method> methods = new TreeMap<>();
        for (Class<?> current = owner; current != null; current = current.getSuperclass()) for (Method method : current.getDeclaredMethods()) EntityWorldSource.remember(methods, method);
        for (Method method : owner.getMethods()) EntityWorldSource.remember(methods, method);
        return methods;
    }

    public static void main(String[] args) throws Exception {
        EntityPlacementProbe.initialize(args[0]);
        Class<?> world = MiningDump.cls(LEVEL);
        Constructor<?> constructor = Arrays.stream(world.getDeclaredConstructors()).filter(value -> !Modifier.isPrivate(value.getModifiers())).reduce((a, b) -> { throw new IllegalStateException("Ambiguous Level constructors"); }).orElseThrow();
        List<String> arguments = new ArrayList<>();
        for (Class<?> parameter : constructor.getParameterTypes()) arguments.add(EntityWorldSource.zero(parameter));
        Map<String, Method> methods = inherited(world);
        Map<String, String> answers = new HashMap<>();
        for (String[] query : QUERIES) for (String owner : OWNERS) {
            Method method;
            try { method = MiningDump.optional(owner, query[0], query[1]); } catch (ClassNotFoundException absent) { continue; }
            Method effective = method == null ? null : methods.get(signature(method));
            if (query[0].equals("containsAnyLiquid") && MiningDump.clsOrNull("net.minecraft.world.level.blockscan.BlockMatcher") == null) continue;
            if (effective != null && !Modifier.isFinal(effective.getModifiers())) answers.put(signature(effective), query[0]);
        }
        StringBuilder source = new StringBuilder("public final class EntityWorldAdapter extends ").append(EntityWorldSource.type(world)).append(" {\n private EntityWorldAdapter() throws Throwable { super(").append(String.join(",", arguments)).append("); }\n");
        for (Method method : methods.values()) {
            int flags = method.getModifiers();
            String answer = answers.get(signature(method));
            boolean silent = method.getReturnType() == void.class && (Modifier.isAbstract(flags) || method.getParameterCount() == 1 && method.getName().equals(packetSink()));
            boolean byId = Arrays.equals(method.getParameterTypes(), new Class<?>[] {UUID.class}) && method.getReturnType().isAssignableFrom(MiningDump.cls(ENTITY));
            if (Modifier.isStatic(flags) || Modifier.isPrivate(flags) || Modifier.isFinal(flags) || !Modifier.isAbstract(flags) && answer == null && !silent && !byId) continue;
            source.append(" @Override ").append(Modifier.isPublic(flags) ? "public " : "protected ").append(EntityWorldSource.type(byId ? MiningDump.cls(ENTITY) : method.getReturnType())).append(' ').append(method.getName()).append('(').append(EntityWorldSource.parameters(method.getParameterTypes())).append(") { ");
            List<String> names = new ArrayList<>();
            for (int index = 0; index < method.getParameterCount(); index++) names.add("p" + index);
            if (answer != null) source.append("return (").append(boxed(method.getReturnType())).append(")VehicleRecorder.answer(this,\"").append(answer).append("\",new Object[]{").append(String.join(",", names)).append("});");
            else if (!silent) source.append("throw new UnsupportedOperationException(\"Unanswered world query: ").append(method).append("\");");
            source.append(" }\n");
        }
        Path output = Paths.get(args[1]);
        Files.write(output.resolve("EntityWorldAdapter.java"), source.append("}\n").toString().getBytes(StandardCharsets.UTF_8));

        Path player = output.resolve("EntityPlayerAdapter.java");
        EntityWorldSource.player(player);
        Method local = MiningDump.method("net.minecraft.world.entity.player.Player", "isLocalPlayer", "");
        String text = new String(Files.readAllBytes(player), StandardCharsets.UTF_8);
        String body = " @Override public boolean " + local.getName() + "() { return VehicleRecorder.isLocal(this); }\n";
        Files.write(player, (text.substring(0, text.lastIndexOf('}')) + body + "}\n").getBytes(StandardCharsets.UTF_8));
    }

    /** The name of the method that sends a packet, which the recorder leaves empty. */
    static String packetSink() throws Exception {
        Method send = MiningDump.optional(LEVEL, "sendPacketToServer", "net.minecraft.network.protocol.Packet");
        return send == null ? "" : send.getName();
    }
}
