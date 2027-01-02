import java.lang.reflect.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;
import java.util.function.Predicate;

/** Runs the scenarios of a script on the release's own client classes: a vehicle with the local player on it in a small client world. Arguments: mappings-or-none, classpath root, script, output. */
public final class VehicleRecorder {
    static final String E = "net.minecraft.world.entity.Entity", BLOCK = "net.minecraft.world.level.block.Block", BOX = "net.minecraft.world.phys.AABB", TYPE = "net.minecraft.world.entity.EntityType", VEC = "net.minecraft.world.phys.Vec3";

    static final Map<List<Integer>, Object> blocks = new HashMap<>();
    static final List<Object> others = new ArrayList<>();
    static final Map<String, Object> states = new HashMap<>();
    static final Set<String> written = new HashSet<>();
    static Object localPlayer, blockRegistry;
    static Method fluidOf;
    static final List<String> lines = new ArrayList<>();

    static Class<?> cls(String name) throws Exception { return MiningDump.cls(name); }
    static Method method(String owner, String name, String args) throws Exception { return MiningDump.method(owner, name, args); }

    public static boolean isLocal(Object player) { return player == localPlayer; }

    public static Object answer(Object world, String query, Object[] args) {
        try {
            switch (query) {
                case "getBlockState": return stateAt(args[0]);
                case "getFluidState": return fluidOf.invoke(stateAt(args[0]));
                case "hasChunk": case "isLoaded": return true;
                case "isRainingAt": return false;
                case "getChunkForCollisions": return world;
                case "getChunk": return wetChunk(world);
                case "getNextEntityId": return EntityPlacementProbe.nextEntityId();
                case "getEntity": return EntityPlacementProbe.entityById((Integer) args[0]);
                case "containsAnyLiquid": return wet(args[0]);
                case "getEntities": return args[0] != null && !cls(E).isInstance(args[0]) ? Collections.emptyList() : near(args[0], args[1], args[2]);
                default: return EntityPlacementProbe.worldValue(query);
            }
        } catch (ReflectiveOperationException failure) { throw new IllegalStateException(failure); }
        catch (RuntimeException | Error failure) { throw failure; }
        catch (Exception failure) { throw new IllegalStateException(failure); }
    }

    static Object chunk;

    /** The overworld of the releases that EntityPlacementProbe.registries does not cover. Movement reads only whether lava runs fast and the height limits. */
    static void overworld() throws Exception {
        Map<String, Object> world = EntityPlacementProbe.worldValues;
        if (world.containsKey("dimensionType")) {
            int floor = (Integer) world.get("getMinY");
            world.put("getMinBuildHeight", floor); world.put("getMaxBuildHeight", floor + (Integer) world.get("getHeight"));
            return;
        }
        if (MiningDump.clsOrNull("net.minecraft.world.level.dimension.NormalDimension") != null) return;
        String dimension = "net.minecraft.world.level.dimension.DimensionType";
        Object value;
        try { value = PushDump.field(dimension, "DEFAULT_OVERWORLD").get(null); }
        catch (NoSuchFieldException moved) {
            Object access = method("net.minecraft.core.RegistryAccess", "builtinCopy", "").invoke(null);
            Object registry = method("net.minecraft.core.RegistryAccess", "registryOrThrow", "net.minecraft.resources.ResourceKey").invoke(access, MiningDump.field("net.minecraft.core.Registry", "DIMENSION_TYPE_REGISTRY"));
            value = method("net.minecraft.core.Registry", "get", EntityPlacementProbe.named(MiningDump.identifierClass)).invoke(registry, MiningDump.identifier("minecraft:overworld"));
        }
        world.put("dimensionType", value);
        world.put("dimension", MiningDump.field("net.minecraft.world.level.Level", "OVERWORLD"));
        Method bottom = MiningDump.optional(dimension, "minY", "");
        int low = bottom == null ? 0 : (Integer) bottom.invoke(value);
        int height = bottom == null ? 256 : (Integer) method(dimension, "height", "").invoke(value);
        world.put("getMinBuildHeight", low); world.put("getMaxBuildHeight", low + height); world.put("getHeight", height);
    }

    /** A fall and a push read the game rules and the damage sources of the world. The client does not apply the damage. */
    static void rules(Object world) throws Exception {
        String rules = present("net.minecraft.world.level.GameRules", "net.minecraft.world.level.gamerules.GameRules");
        Object value = null;
        for (Constructor<?> constructor : cls(rules).getConstructors()) {
            if (constructor.getParameterCount() == 0) value = constructor.newInstance();
            else if (constructor.getParameterCount() == 1 && constructor.getParameterTypes()[0] == MiningDump.clsOrNull("net.minecraft.world.flag.FeatureFlagSet")) value = constructor.newInstance(EntityPlacementProbe.worldValue("enabledFeatures"));
        }
        EntityPlacementProbe.worldValues.put("getGameRules", Objects.requireNonNull(value, rules));
        for (String seeds : new String[] {"threadSafeRandom", "soundSeedGenerator"})
            try { PushDump.field("net.minecraft.world.level.Level", seeds).set(world, EntityPlacementProbe.worldValue("getRandom")); } catch (NoSuchFieldException absent) { }
        Field sources;
        try { sources = PushDump.field("net.minecraft.world.level.Level", "damageSources"); } catch (NoSuchFieldException absent) { return; }
        sources.set(world, cls("net.minecraft.world.damagesource.DamageSources").getConstructors()[0].newInstance(EntityPlacementProbe.worldValue("registryAccess")));
    }

    /** 1.14.4 reads the blocks of a collision query from the chunk. */
    static Object blockChunk() throws Exception {
        Class<?> state = PushDump.stateMethod("getBlock", "").getDeclaringClass();
        return Proxy.newProxyInstance(PushDump.loader, new Class<?>[] {cls("net.minecraft.world.level.chunk.ChunkAccess")}, (proxy, called, arguments) -> {
            if (called.getReturnType() == state && called.getParameterCount() == 1) return stateAt(arguments[0]);
            throw new UnsupportedOperationException("Unanswered chunk query: " + called);
        });
    }

    /** From 26.1 the fluid step asks each chunk section whether it holds any fluid before it reads the blocks. This chunk always says yes, so the step reads the blocks. */
    static Object wetChunk(Object world) throws Exception {
        if (chunk != null) return chunk;
        if (cls("net.minecraft.world.level.chunk.ChunkAccess").isInterface()) return chunk = blockChunk();
        String access = "net.minecraft.world.level.chunk.ChunkAccess", part = "net.minecraft.world.level.chunk.LevelChunkSection";
        Class<?> unsafeClass = Class.forName("sun.misc.Unsafe");
        Field singleton = unsafeClass.getDeclaredField("theUnsafe"); singleton.setAccessible(true);
        Method allocate = unsafeClass.getMethod("allocateInstance", Class.class);
        Object section = allocate.invoke(singleton.get(null), cls(part));
        PushDump.field(part, "fluidCount").setShort(section, (short) 1);
        Object sections = Array.newInstance(cls(part), 64);
        for (int index = 0; index < 64; index++) Array.set(sections, index, section);
        Object made = allocate.invoke(singleton.get(null), cls("net.minecraft.world.level.chunk.LevelChunk"));
        PushDump.field(access, "sections").set(made, sections);
        PushDump.field(access, "levelHeightAccessor").set(made, world);
        return chunk = made;
    }

    /** From 26.3 the liquid test scans the stored sections of a chunk. This world has none, so it tests the cells from corner to corner that the scan visits. */
    static boolean wet(Object box) throws Exception {
        int[] from = new int[3], to = new int[3];
        for (int axis = 0; axis < 3; axis++) {
            from[axis] = (int) Math.floor(PushDump.field(BOX, new String[] {"minX", "minY", "minZ"}[axis]).getDouble(box));
            to[axis] = (int) Math.floor(PushDump.field(BOX, new String[] {"maxX", "maxY", "maxZ"}[axis]).getDouble(box));
        }
        for (int x = from[0]; x <= to[0]; x++) for (int y = from[1]; y <= to[1]; y++) for (int z = from[2]; z <= to[2]; z++) {
            Object state = blocks.get(Arrays.asList(x, y, z));
            if (state != null && !(Boolean) method("net.minecraft.world.level.material.FluidState", "isEmpty", "").invoke(fluidOf.invoke(state))) return true;
        }
        return false;
    }

    static Object stateAt(Object pos) throws Exception {
        String vec = "net.minecraft.core.Vec3i";
        Object state = blocks.get(Arrays.asList((Integer) method(vec, "getX", "").invoke(pos), (Integer) method(vec, "getY", "").invoke(pos), (Integer) method(vec, "getZ", "").invoke(pos)));
        return state == null ? EntityPlacementProbe.worldValue("getBlockState") : state;
    }

    @SuppressWarnings("unchecked")
    static List<Object> near(Object except, Object box, Object wanted) throws Exception {
        List<Object> found = new ArrayList<>();
        Method meets = method(BOX, "intersects", BOX);
        for (Object other : others)
            if (other != except && (Boolean) meets.invoke(box, method(E, "getBoundingBox", "").invoke(other)) && (wanted == null || ((Predicate<Object>) wanted).test(other))) found.add(other);
        return found;
    }

    /** Finds a member by its mapped name on the runtime class of an entity. */
    static Field field(Object target, String name) throws Exception {
        for (Class<?> current = target.getClass(); current != null; current = current.getSuperclass()) {
            try { return PushDump.field(EntityPlacementProbe.named(current), name); } catch (NoSuchFieldException | ClassNotFoundException inherited) { }
        }
        return null;
    }
    static Method call(Object target, String name, String args) throws Exception {
        for (Class<?> current = target.getClass(); current != null; current = current.getSuperclass()) {
            try { return method(EntityPlacementProbe.named(current), name, args); } catch (NoSuchMethodException | ClassNotFoundException inherited) { }
        }
        return null;
    }
    static Object get(Object target, String name) throws Exception { Field field = field(target, name); return field == null ? null : field.get(target); }

    static double coordinate(Object entity, String axis) throws Exception {
        Method read = MiningDump.optional(E, "get" + axis.toUpperCase(), "");
        return read != null ? (Double) read.invoke(entity) : PushDump.field(E, axis).getDouble(entity);
    }
    static float yaw(Object entity) throws Exception {
        Method read = MiningDump.optional(E, "getYRot", "");
        return read != null ? (Float) read.invoke(entity) : PushDump.field(E, "yRot").getFloat(entity);
    }
    static void turn(Object entity, float value) throws Exception {
        Method set = MiningDump.optional(E, "setYRot", "float");
        if (set != null) set.invoke(entity, value); else PushDump.field(E, "yRot").setFloat(entity, value);
    }
    static Object vector(double x, double y, double z) throws Exception { return cls(VEC).getConstructor(double.class, double.class, double.class).newInstance(x, y, z); }
    static String text(Object value) { return String.valueOf(value); }

    /** Reads a state such as minecraft:water[level=3]. */
    static Object state(String text) throws Exception {
        Object known = states.get(text);
        if (known != null) return known;
        int bracket = text.indexOf('[');
        String id = bracket < 0 ? text : text.substring(0, bracket);
        Object block = null;
        for (Object candidate : (Iterable<?>) blockRegistry) if (MiningDump.key(blockRegistry, candidate).equals(id)) block = candidate;
        if (block == null) return null;
        Object state = method(BLOCK, "defaultBlockState", "").invoke(block);
        if (bracket >= 0) {
            Object definition = method(BLOCK, "getStateDefinition", "").invoke(block);
            String owner = "net.minecraft.world.level.block.state.StateDefinition", property = "net.minecraft.world.level.block.state.properties.Property";
            for (String pair : text.substring(bracket + 1, text.length() - 1).split(",")) {
                String[] parts = pair.split("=");
                Object key = method(owner, "getProperty", "java.lang.String").invoke(definition, parts[0]);
                Object value = ((Optional<?>) method(property, "getValue", "java.lang.String").invoke(key, parts[1])).orElseThrow();
                state = setter().invoke(state, key, value);
            }
        }
        states.put(text, state);
        return state;
    }
    static Method setter() throws Exception {
        for (String owner : new String[] {"StateHolder", "AbstractStateHolder"}) {
            try { return method("net.minecraft.world.level.block.state." + owner, "setValue", "net.minecraft.world.level.block.state.properties.Property,java.lang.Comparable"); }
            catch (NoSuchMethodException | ClassNotFoundException other) { }
        }
        throw new NoSuchMethodException("setValue");
    }

    static void describe(String text, Object state, Object world) throws Exception {
        if (!written.add(text)) return;
        Object block = PushDump.stateMethod("getBlock", "").invoke(state);
        List<String> flags = new ArrayList<>();
        Object fluid = fluidOf.invoke(state);
        boolean wet = !(Boolean) method("net.minecraft.world.level.material.FluidState", "isEmpty", "").invoke(fluid);
        boolean liquid = text.startsWith("minecraft:water") || text.startsWith("minecraft:lava");
        if (liquid) flags.add("fluid"); else if (wet) flags.add("waterlogged");
        Object shape = PushDump.stateMethod("getCollisionShape", "net.minecraft.world.level.BlockGetter,net.minecraft.core.BlockPos").invoke(state, world, MiningDump.field("net.minecraft.core.BlockPos", "ZERO"));
        List<String> boxes = new ArrayList<>();
        for (Object box : (List<?>) method("net.minecraft.world.phys.shapes.VoxelShape", "toAabbs", "").invoke(shape)) {
            List<String> sides = new ArrayList<>();
            for (String side : new String[] {"minX", "minY", "minZ", "maxX", "maxY", "maxZ"}) sides.add(text(PushDump.field(BOX, side).getDouble(box)));
            boxes.add(String.join(" ", sides));
        }
        if (!boxes.isEmpty()) flags.add("blocks");
        lines.add(String.join("\t", "block", text, factor(block, "getFriction"), factor(block, "getSpeedFactor"), factor(block, "getJumpFactor"), String.join(",", flags), String.join(";", boxes)));
    }
    static String factor(Object block, String name) throws Exception {
        for (String owner : new String[] {BLOCK, "net.minecraft.world.level.block.state.BlockBehaviour"}) {
            Method read = null;
            try { read = MiningDump.optional(owner, name, ""); } catch (ClassNotFoundException absent) { }
            if (read != null) return text(read.invoke(block));
        }
        return "1.0";
    }

    static Object create(String id, Object world) throws Exception {
        Object registry = MiningDump.registry("ENTITY_TYPE");
        for (String name : id.endsWith("oak_boat") ? new String[] {id, "minecraft:boat"} : id.endsWith("oak_chest_boat") ? new String[] {id, "minecraft:chest_boat"} : new String[] {id})
            for (Object type : (Iterable<?>) registry)
                if (MiningDump.key(registry, type).equals(name)) return method(TYPE + "$EntityFactory", "create", TYPE + ",net.minecraft.world.level.Level").invoke(PushDump.field(TYPE, "factory").get(type), type, world);
        return null;
    }

    static void place(Object entity, double x, double y, double z, float yaw) throws Exception {
        method(E, "setPos", "double,double,double").invoke(entity, x, y, z);
        turn(entity, yaw);
        remember(entity);
    }

    /** Keeps the position and rotation of the last tick, as the client level does before it ticks an entity. */
    static void remember(Object entity) throws Exception {
        for (String axis : new String[] {"x", "y", "z"}) for (String name : new String[] {axis + "o", axis + "Old"}) PushDump.field(E, name).setDouble(entity, coordinate(entity, axis));
        PushDump.field(E, "yRotO").setFloat(entity, yaw(entity));
    }

    static void ride(Object vehicle, List<Object> riders) throws Exception {
        PushDump.field(E, "passengers").set(vehicle, Class.forName("com.google.common.collect.ImmutableList").getMethod("copyOf", Collection.class).invoke(null, riders));
        for (Object rider : riders) PushDump.field(E, "vehicle").set(rider, vehicle);
    }

    static String flag(Object value) { return Boolean.TRUE.equals(value) ? "1" : "0"; }

    static void record(Object vehicle, String keys) throws Exception {
        Object velocity = method(E, "getDeltaMovement", "").invoke(vehicle);
        List<String> row = new ArrayList<>(Arrays.asList("tick", keys));
        for (String axis : new String[] {"x", "y", "z"}) row.add(text(coordinate(vehicle, axis)));
        for (String axis : new String[] {"x", "y", "z"}) row.add(text(PushDump.field(VEC, axis).getDouble(velocity)));
        row.add(text(yaw(vehicle)));
        row.add(text(get(vehicle, "deltaRotation")));
        Method ground = MiningDump.optional(E, "onGround", "");
        row.add(flag(ground != null ? ground.invoke(vehicle) : PushDump.field(E, "onGround").get(vehicle)));
        Object status = get(vehicle, "status");
        row.add(status == null ? "-" : ((Enum<?>) status).name());
        Method paddle = call(vehicle, "getPaddleState", "int");
        row.add(flag(paddle.invoke(vehicle, 0)) + flag(paddle.invoke(vehicle, 1)));
        row.add(text(yaw(localPlayer)));
        for (String axis : new String[] {"x", "y", "z"}) row.add(text(coordinate(localPlayer, axis)));
        lines.add(String.join("\t", row));
    }

    /** One client tick of a ridden boat. The keys of a tick reach the boat after it moved, so they act in the next tick. */
    static void tickBoat(Object vehicle, String keys) throws Exception {
        remember(vehicle);
        method(E, "tick", "").invoke(vehicle);
        for (Object rider : (List<?>) method(E, "getPassengers", "").invoke(vehicle)) { remember(rider); call(vehicle, "positionRider", E).invoke(vehicle, rider); }
        Method input = call(vehicle, "setInput", "boolean,boolean,boolean,boolean");
        input.invoke(vehicle, keys.contains("A"), keys.contains("D"), keys.contains("W"), keys.contains("S"));
        record(vehicle, keys);
    }

    static final String LIVING = "net.minecraft.world.entity.LivingEntity", MOB = "net.minecraft.world.entity.Mob", HORSE = "net.minecraft.world.entity.animal.horse.AbstractHorse", PIG = "net.minecraft.world.entity.animal.Pig", STACK = "net.minecraft.world.item.ItemStack";

    /** A class that moved between packages. */
    static String present(String... names) throws Exception {
        for (String name : names) if (MiningDump.clsOrNull(name) != null) return name;
        throw new ClassNotFoundException(names[0]);
    }
    static String horse() throws Exception { return present(HORSE, "net.minecraft.world.entity.animal.equine.AbstractHorse"); }
    static String pig() throws Exception { return present(PIG, "net.minecraft.world.entity.animal.pig.Pig"); }

    /** Calls the first of several signatures that this release has. */
    static Object callAny(String owner, String name, Object target, String[] signatures, Object... args) throws Exception {
        for (String signature : signatures) {
            Method found = null;
            try { found = MiningDump.optional(owner, name, signature); } catch (ClassNotFoundException absent) { }
            if (found != null) return found.invoke(target, args);
        }
        throw new NoSuchMethodException(owner + "." + name);
    }

    static Object attribute(Object entity, String name) throws Exception {
        Object key;
        if (MiningDump.clsOrNull("net.minecraft.world.entity.ai.attributes.Attributes") != null) key = MiningDump.field("net.minecraft.world.entity.ai.attributes.Attributes", name);
        else key = name.equals("JUMP_STRENGTH") ? MiningDump.field(horse(), name) : MiningDump.field("net.minecraft.world.entity.monster.SharedMonsterAttributes", name);
        return callAny(LIVING, "getAttribute", entity, new String[] {"net.minecraft.core.Holder", "net.minecraft.world.entity.ai.attributes.Attribute"}, key);
    }
    static void setAttribute(Object entity, String name, double value) throws Exception {
        method("net.minecraft.world.entity.ai.attributes.AttributeInstance", "setBaseValue", "double").invoke(attribute(entity, name), value);
    }

    static Object item(String id) throws Exception {
        Object registry = MiningDump.registry("ITEM");
        for (Object item : (Iterable<?>) registry)
            if (MiningDump.key(registry, item).equals(id)) return cls(STACK).getConstructor(cls("net.minecraft.world.level.ItemLike")).newInstance(item);
        throw new IllegalArgumentException(id);
    }

    static void saddle(Object mount, String kind) throws Exception {
        String slots = "net.minecraft.world.entity.EquipmentSlot";
        if (kind.equals("happy_ghast")) { method(LIVING, "setItemSlot", slots + "," + STACK).invoke(mount, MiningDump.field(slots, "BODY"), item("minecraft:white_harness")); return; }
        boolean isHorse = cls(horse()).isInstance(mount);
        if (isHorse) method(horse(), "setFlag", "int,boolean").invoke(mount, 2, true);
        if (PushDump.fieldN2O.getOrDefault(slots, Collections.emptyMap()).containsKey("SADDLE") || Arrays.stream(cls(slots).getEnumConstants()).anyMatch(slot -> ((Enum<?>) slot).name().equals("SADDLE"))) {
            method(LIVING, "setItemSlot", slots + "," + STACK).invoke(mount, MiningDump.field(slots, "SADDLE"), item("minecraft:saddle"));
            return;
        }
        if (isHorse) { method(horse(), "setFlag", "int,boolean").invoke(mount, 4, true); return; }
        sync(mount, "DATA_SADDLE_ID", true);
    }

    /** Sets a value as the server does: the class that declares the accessor is found by name. */
    static void sync(Object entity, String accessor, Object value) throws Exception {
        method("net.minecraft.network.syncher.SynchedEntityData", "set", "net.minecraft.network.syncher.EntityDataAccessor,java.lang.Object").invoke(PushDump.field(E, "entityData").get(entity), field(entity, accessor).get(null), value);
    }

    static final String STICKS = "pig carrot_on_a_stick strider warped_fungus_on_a_stick";
    static long time;
    static void clock(long now) { time = now; EntityPlacementProbe.worldValues.put("getGameTime", now); }

    /** Leaves the input of a rider as its own tick does, by the rules of KeyboardInput and LocalPlayer. */
    static void hold(String keys) throws Exception {
        float left = (keys.contains("A") ? 1F : 0F) - (keys.contains("D") ? 1F : 0F), forward = (keys.contains("W") ? 1F : 0F) - (keys.contains("S") ? 1F : 0F);
        String local = "net.minecraft.client.player.LocalPlayer", vec = "net.minecraft.world.phys.Vec2";
        Method square = MiningDump.optional(local, "modifyInputSpeedForSquareMovement", vec);
        if (square == null) { left *= 0.98F; forward *= 0.98F; }
        else if (left != 0F || forward != 0F) {
            Object keysVector = cls(vec).getConstructor(float.class, float.class).newInstance(left, forward);
            Object input = square.invoke(null, method(vec, "scale", "float").invoke(method(vec, "normalized", "").invoke(keysVector), 0.98F));
            left = PushDump.field(vec, "x").getFloat(input); forward = PushDump.field(vec, "y").getFloat(input);
        }
        PushDump.field(LIVING, "xxa").setFloat(localPlayer, left);
        PushDump.field(LIVING, "zza").setFloat(localPlayer, forward);
        PushDump.field(LIVING, "jumping").setBoolean(localPlayer, keys.contains("J"));
    }

    static Object mount(String[] p, Object world) throws Exception {
        Object mount = create("minecraft:" + p[1], world);
        if (mount == null) return null;
        place(mount, Double.parseDouble(p[2]), Double.parseDouble(p[3]), Double.parseDouble(p[4]), Float.parseFloat(p[5]));
        method(E, "setSilent", "boolean").invoke(mount, true);
        PushDump.field(E, "firstTick").setBoolean(mount, false);
        clock(1000);
        setAttribute(mount, p[1].equals("happy_ghast") ? "FLYING_SPEED" : "MOVEMENT_SPEED", Double.parseDouble(p[6]));
        if (cls(horse()).isInstance(mount)) setAttribute(mount, "JUMP_STRENGTH", Double.parseDouble(p[7]));
        if (MiningDump.clsOrNull("net.minecraft.world.entity.TamableAnimal") != null && cls("net.minecraft.world.entity.TamableAnimal").isInstance(mount)) call(mount, "setTame", "boolean,boolean").invoke(mount, true, false);
        saddle(mount, p[1]);
        localPlayer = EntityPlacementProbe.player(world);
        place(localPlayer, Double.parseDouble(p[2]), Double.parseDouble(p[3]), Double.parseDouble(p[4]), Float.parseFloat(p[5]));
        int stick = Arrays.asList(STICKS.split(" ")).indexOf(p[1]);
        if (stick >= 0) callAny(LIVING, "setItemInHand", localPlayer, new String[] {"net.minecraft.world.InteractionHand," + STACK}, MiningDump.field("net.minecraft.world.InteractionHand", "MAIN_HAND"), item("minecraft:" + STICKS.split(" ")[stick + 1]));
        ride(mount, Collections.singletonList(localPlayer));
        hold("-");
        return mount;
    }

    /** The synchronized value behind an accessor, or null for an entity without it. */
    static Object accessor(Object entity, String name) throws Exception {
        Field accessor = field(entity, name);
        return accessor == null ? null : method("net.minecraft.network.syncher.SynchedEntityData", "get", "net.minecraft.network.syncher.EntityDataAccessor").invoke(PushDump.field(E, "entityData").get(entity), accessor.get(null));
    }

    static void pitch(Object entity, float value) throws Exception {
        Method set = MiningDump.optional(E, "setXRot", "float");
        if (set != null) set.invoke(entity, value); else PushDump.field(E, "xRot").setFloat(entity, value);
    }

    static boolean standing(Object mount) throws Exception { return cls(horse()).isInstance(mount) && (Boolean) method(horse(), "isStanding", "").invoke(mount); }

    /** One client tick of a ridden mount. The player ticks after its mount, so the keys of a tick act in the next one. */
    static void tickMount(Object mount, String keys) throws Exception {
        remember(mount);
        PushDump.field(E, "tickCount").setInt(mount, PushDump.field(E, "tickCount").getInt(mount) + 1);
        // Through 1.19.2 the random ambient sound also makes a horse stand on its hind legs. A recording has no random part, so no sound is due.
        PushDump.field("net.minecraft.world.entity.Mob", "ambientSoundTime").setInt(mount, -80);
        method(E, "tick", "").invoke(mount);
        List<String> seats = new ArrayList<>();
        for (Object rider : (List<?>) method(E, "getPassengers", "").invoke(mount)) {
            remember(rider);
            call(mount, "positionRider", E).invoke(mount, rider);
            for (String axis : new String[] {"x", "y", "z"}) seats.add(text(coordinate(rider, axis)));
        }
        hold(keys);
        Object velocity = method(E, "getDeltaMovement", "").invoke(mount);
        List<String> row = new ArrayList<>(Arrays.asList("tick", keys));
        for (String axis : new String[] {"x", "y", "z"}) row.add(text(coordinate(mount, axis)));
        for (String axis : new String[] {"x", "y", "z"}) row.add(text(PushDump.field(VEC, axis).getDouble(velocity)));
        row.add(text(yaw(mount)));
        Method ground = MiningDump.optional(E, "onGround", "");
        row.add(flag(ground != null ? ground.invoke(mount) : PushDump.field(E, "onGround").get(mount)));
        row.add(flag(standing(mount)));
        Object pose = accessor(mount, "LAST_POSE_CHANGE_TICK"), cooldown = get(mount, "dashCooldown"), cold = accessor(mount, "DATA_SUFFOCATING");
        row.add(pose == null ? "-" : text(pose));
        row.add(cooldown == null ? "-" : text(cooldown));
        row.add(cold == null ? "-" : flag(cold));
        row.addAll(seats);
        lines.add(String.join("\t", row));
        clock(time + 1);
    }

    static Map<String, Object> elements(Object registry) throws Exception {
        Map<String, Object> elements = new HashMap<>();
        for (Object value : (Iterable<?>) registry) elements.put(MiningDump.key(registry, value), value);
        return elements;
    }

    /** Binds the tags of a registry other than blocks, as MiningDump.bindTags does for blocks. */
    static void bindTags(Path classpath, String registryName, String tagClass, String valueClass, String folder) throws Exception {
        Path root = classpath.resolve("data/minecraft/tags/" + folder);
        if (!Files.isDirectory(root)) root = classpath.resolve("data/minecraft/tags/" + folder + "s");
        Map<String, Map<String, Object>> raw = MiningDump.readTags(root);
        Object registry = MiningDump.registry(registryName);
        Map<String, Object> elements = elements(registry);
        Map<String, Set<Object>> resolved = new TreeMap<>();
        for (String name : raw.keySet()) MiningDump.resolveTag(name, raw, resolved, new HashSet<>(), elements);
        String identifier = EntityPlacementProbe.named(MiningDump.identifierClass);
        Method create = MiningDump.clsOrNull("net.minecraft.tags.TagKey") == null ? null : MiningDump.optional("net.minecraft.tags.TagKey", "create", "net.minecraft.resources.ResourceKey," + identifier);
        if (create != null) {
            Object key = method("net.minecraft.core.Registry", "key", "").invoke(registry);
            Method holder = method(valueClass, "builtInRegistryHolder", "");
            Map<Object, List<Object>> contents = new HashMap<>();
            for (Map.Entry<String, Set<Object>> tag : resolved.entrySet()) {
                List<Object> holders = new ArrayList<>();
                for (Object value : tag.getValue()) holders.add(holder.invoke(value));
                contents.put(create.invoke(null, key, MiningDump.identifier(tag.getKey())), holders);
            }
            Method prepare = MiningDump.clsOrNull("net.minecraft.tags.TagLoader$LoadResult") == null ? null : MiningDump.optional("net.minecraft.core.Registry", "prepareTagReload", "net.minecraft.tags.TagLoader$LoadResult");
            if (prepare == null) { method("net.minecraft.core.Registry", "bindTags", "java.util.Map").invoke(registry, contents); return; }
            Object load = cls("net.minecraft.tags.TagLoader$LoadResult").getDeclaredConstructor(cls("net.minecraft.resources.ResourceKey"), Map.class).newInstance(key, contents);
            method("net.minecraft.core.Registry$PendingTags", "apply", "").invoke(prepare.invoke(registry, load));
            return;
        }
        Map<Object, Object> tags = new HashMap<>();
        Method tagOf = MiningDump.optional("net.minecraft.tags.Tag", "fromSet", "java.util.Set");
        for (Map.Entry<String, Set<Object>> tag : resolved.entrySet()) {
            Object id = MiningDump.identifier(tag.getKey());
            if (tagOf != null) { tags.put(id, tagOf.invoke(null, tag.getValue())); continue; }
            Object entry = cls("net.minecraft.tags.Tag$ValuesEntry").getConstructor(Collection.class).newInstance(tag.getValue());
            tags.put(id, cls("net.minecraft.tags.Tag").getConstructor(MiningDump.identifierClass, Collection.class, boolean.class).newInstance(id, Collections.singletonList(entry), false));
        }
        if (MiningDump.clsOrNull("net.minecraft.tags.StaticTagHelper") != null) {
            Method rebind = method("net.minecraft.tags.StaticTagHelper$Wrapper", "rebind", "java.util.function.Function");
            java.util.function.Function<Object, Object> lookup = tags::get;
            for (Object wrapper : (Iterable<?>) PushDump.field("net.minecraft.tags.StaticTagHelper", "wrappers").get(MiningDump.field(tagClass, "HELPER"))) rebind.invoke(wrapper, lookup);
            return;
        }
        java.util.function.Function<Object, Optional<Object>> lookup = id -> Optional.ofNullable(elements.get(id.toString()));
        Object collection = cls("net.minecraft.tags.TagCollection").getConstructor(java.util.function.Function.class, String.class, boolean.class, String.class).newInstance(lookup, "tags/" + folder, false, folder);
        PushDump.field("net.minecraft.tags.TagCollection", "tags").set(collection, tags);
        method(tagClass, "reset", "net.minecraft.tags.TagCollection").invoke(null, collection);
    }

    public static void main(String[] args) throws Exception {
        java.io.PrintStream errors = System.err;
        try { run(args); }
        catch (Throwable failure) {
            while (failure instanceof InvocationTargetException && failure.getCause() != null) failure = failure.getCause();
            failure.printStackTrace(errors);
            errors.flush();
            System.exit(1);
        }
    }

    static void run(String[] args) throws Exception {
        EntityPlacementProbe.initialize(args[0]);
        Path root = Paths.get(args[1]);
        blockRegistry = MiningDump.registry("BLOCK");
        MiningDump.bindTags(root, blockRegistry);
        bindTags(root, "FLUID", "net.minecraft.tags.FluidTags", "net.minecraft.world.level.material.Fluid", "fluid");
        bindTags(root, "ENTITY_TYPE", "net.minecraft.tags.EntityTypeTags", TYPE, "entity_type");
        fluidOf = PushDump.stateMethod("getFluidState", "");
        Object world = EntityPlacementProbe.world();
        overworld();
        rules(world);
        Object vehicle = null, second = null;
        boolean skipped = false, mounted = false;
        int start = 0;
        for (String line : Files.readAllLines(Paths.get(args[2]))) {
            if (line.isEmpty() || line.startsWith("#")) continue;
            String[] p = line.split(" ");
            if (p[0].equals("scenario")) {
                blocks.clear(); others.clear(); vehicle = null; skipped = false; mounted = false;
                start = lines.size();
                lines.add("scenario\t" + p[1]);
                continue;
            }
            if (skipped) continue;
            switch (p[0]) {
                case "fill": {
                    Object state = state(p[7]);
                    if (state == null) { skipped = true; lines.subList(start, lines.size()).removeIf(l -> !l.startsWith("block\t")); break; }
                    describe(p[7], state, world);
                    for (int x = Integer.parseInt(p[1]); x <= Integer.parseInt(p[4]); x++) for (int y = Integer.parseInt(p[2]); y <= Integer.parseInt(p[5]); y++) for (int z = Integer.parseInt(p[3]); z <= Integer.parseInt(p[6]); z++) blocks.put(Arrays.asList(x, y, z), state);
                    lines.add(String.join("\t", p));
                    break;
                }
                case "boat": {
                    vehicle = create("minecraft:oak_boat", world);
                    place(vehicle, Double.parseDouble(p[1]), Double.parseDouble(p[2]), Double.parseDouble(p[3]), Float.parseFloat(p[4]));
                    method(E, "setSilent", "boolean").invoke(vehicle, true);
                    localPlayer = EntityPlacementProbe.player(world);
                    second = EntityPlacementProbe.player(world);
                    place(localPlayer, Double.parseDouble(p[1]), Double.parseDouble(p[2]), Double.parseDouble(p[3]), Float.parseFloat(p[4]));
                    ride(vehicle, p[5].equals("2") ? Arrays.asList(localPlayer, second) : Collections.singletonList(localPlayer));
                    lines.add(String.join("\t", p));
                    break;
                }
                case "velocity": {
                    method(E, "setDeltaMovement", VEC).invoke(vehicle, vector(Double.parseDouble(p[1]), Double.parseDouble(p[2]), Double.parseDouble(p[3])));
                    lines.add(String.join("\t", p));
                    break;
                }
                case "event": {
                    call(vehicle, "handleEntityEvent", "byte").invoke(vehicle, Byte.parseByte(p[1]));
                    lines.add(String.join("\t", p));
                    break;
                }
                case "ticks":
                    for (int i = 0; i < Integer.parseInt(p[1]); i++) { if (mounted) tickMount(vehicle, p[2]); else tickBoat(vehicle, p[2]); }
                    break;
                case "mount": {
                    vehicle = mount(p, world);
                    mounted = true;
                    if (vehicle == null) { skipped = true; lines.subList(start, lines.size()).removeIf(l -> !l.startsWith("block\t")); break; }
                    Object body = method(E, "getBoundingBox", "").invoke(vehicle);
                    lines.add(String.join("\t", p) + "\t" + text((float) (PushDump.field(BOX, "maxX").getDouble(body) - PushDump.field(BOX, "minX").getDouble(body))) + "\t" + text((float) (PushDump.field(BOX, "maxY").getDouble(body) - PushDump.field(BOX, "minY").getDouble(body))));
                    break;
                }
                case "look": turn(localPlayer, Float.parseFloat(p[1])); if (p.length > 2) pitch(localPlayer, Float.parseFloat(p[2])); lines.add(String.join("\t", p)); break;
                case "jump": call(vehicle, "onPlayerJump", "int").invoke(vehicle, Integer.parseInt(p[1])); lines.add(String.join("\t", p)); break;
                case "stand": method(horse(), "setFlag", "int,boolean").invoke(vehicle, 32, p[1].equals("1")); lines.add(String.join("\t", p)); break;
                case "boost": sync(vehicle, "DATA_BOOST_TIME", Integer.parseInt(p[1])); lines.add(String.join("\t", p)); break;
                case "sprint": call(localPlayer, "setSprinting", "boolean").invoke(localPlayer, p[1].equals("1")); lines.add(String.join("\t", p)); break;
                case "dash": sync(vehicle, "DASH", p[1].equals("1")); lines.add(String.join("\t", p)); break;
                case "sit": {
                    long since = time - Long.parseLong(p[2]);
                    boolean sits = p[1].equals("1");
                    method(E, "setPose", "net.minecraft.world.entity.Pose").invoke(vehicle, MiningDump.field("net.minecraft.world.entity.Pose", sits ? "SITTING" : "STANDING"));
                    sync(vehicle, "LAST_POSE_CHANGE_TICK", sits ? -since : since);
                    lines.add("pose\t" + (sits ? -since : since));
                    break;
                }
                case "rider": {
                    List<Object> riders = new ArrayList<>((List<?>) method(E, "getPassengers", "").invoke(vehicle));
                    riders.add(EntityPlacementProbe.player(world));
                    ride(vehicle, riders);
                    break;
                }
                default: throw new IllegalArgumentException(line);
            }
        }
        List<String> table = new ArrayList<>(), rest = new ArrayList<>();
        for (String line : lines) (line.startsWith("block\t") ? table : rest).add(line);
        table.addAll(rest);
        Files.write(Paths.get(args[3]), (String.join("\n", table) + "\n").getBytes(StandardCharsets.UTF_8));
        System.out.println("lines=" + table.size());
    }
}
