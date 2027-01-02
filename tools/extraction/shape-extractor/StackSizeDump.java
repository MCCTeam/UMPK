import java.io.PrintStream;
import java.io.Reader;
import java.lang.reflect.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;

/** Measures every registered item's default maximum stack size through the native accessors. Arguments: mappings-or-none-or-symbols.json, output.json. A symbols file, written by measure_item_stack_sizes.py, names the members of a jar without published mappings. */
public final class StackSizeDump {
    interface Call { Object of(Object value) throws Exception; }

    /** Vanilla's bootstrap replaces System.out with a logging stream. */
    static final PrintStream OUT = System.out;

    static Object items;
    static Call key, size, stack, stackSize;

    static void report(String role, Class<?> type) {
        OUT.println("native " + role + " class " + type.getName() + " from " + type.getProtectionDomain().getCodeSource().getLocation());
    }

    static Constructor<?> stackConstructor(Class<?> stack, Class<?> item) {
        List<Constructor<?>> found = new ArrayList<>();
        for (Constructor<?> candidate : stack.getConstructors())
            if (candidate.getParameterCount() == 1 && candidate.getParameterTypes()[0].isAssignableFrom(item)) found.add(candidate);
        if (found.size() != 1) throw new IllegalStateException("Item stack constructors: " + found);
        return found.get(0);
    }

    static void bindMapped(String mappings) throws Exception {
        PushDump.loader = StackSizeDump.class.getClassLoader();
        if (!mappings.equals("none")) PushDump.parse(Paths.get(mappings));
        Method detect = MiningDump.optional("net.minecraft.SharedConstants", "tryDetectVersion", "");
        if (detect != null) detect.invoke(null);
        MiningDump.method("net.minecraft.server.Bootstrap", "bootStrap", "").invoke(null);
        MiningDump.initializeComponents();
        items = MiningDump.registry("ITEM");
        String item = "net.minecraft.world.item.Item", itemStack = "net.minecraft.world.item.ItemStack";
        Method itemSize = MiningDump.optional(item, "getMaxStackSize", "");
        if (itemSize == null) itemSize = MiningDump.method(item, "getDefaultMaxStackSize", "");
        Method stackLimit = MiningDump.optional(itemStack, "getMaxStackSize", "");
        if (stackLimit == null) stackLimit = MiningDump.method("net.minecraft.world.item.ItemInstance", "getMaxStackSize", "");
        Method defaultStack = MiningDump.optional(item, "getDefaultInstance", "");
        Constructor<?> constructor = defaultStack == null ? stackConstructor(MiningDump.cls(itemStack), MiningDump.cls(item)) : null;
        bind(value -> MiningDump.key(items, value), itemSize, defaultStack, constructor, stackLimit);
        report("item", MiningDump.cls(item));
        report("stack", MiningDump.cls(itemStack));
    }

    @SuppressWarnings("unchecked")
    static void bindSymbols(Path path) throws Exception {
        Object gson = Class.forName("com.google.gson.Gson").getConstructor().newInstance();
        Map<String, Object> symbols;
        try (Reader reader = Files.newBufferedReader(path)) {
            symbols = (Map<String, Object>) gson.getClass().getMethod("fromJson", Reader.class, Class.class).invoke(gson, reader, Map.class);
        }
        Class.forName((String) symbols.get("bootstrap")).getMethod((String) symbols.get("boot")).invoke(null);
        Class<?> item = Class.forName((String) symbols.get("item")), itemStack = Class.forName((String) symbols.get("stack"));
        items = LegacyMiningGeneric.registry(((Map<String, List<?>>) symbols.get("registries")).get("item"));
        Method itemKey = LegacyMiningGeneric.key(items, ((Iterable<?>) items).iterator().next());
        bind(value -> itemKey.invoke(items, value), item.getMethod((String) symbols.get("item_max_stack_size")), null,
            stackConstructor(itemStack, item), itemStack.getMethod((String) symbols.get("stack_max_stack_size")));
        report("item", item);
        report("stack", itemStack);
    }

    static void bind(Call itemKey, Method itemSize, Method defaultStack, Constructor<?> constructor, Method stackLimit) {
        if (itemSize.getReturnType() != int.class || stackLimit.getReturnType() != int.class)
            throw new IllegalStateException("Stack size accessors must return int: " + itemSize + ", " + stackLimit);
        key = itemKey;
        size = itemSize::invoke;
        stack = value -> defaultStack != null ? defaultStack.invoke(value) : constructor.newInstance(value);
        stackSize = stackLimit::invoke;
    }

    public static void main(String[] args) throws Exception {
        if (args[0].endsWith(".json")) bindSymbols(Paths.get(args[0])); else bindMapped(args[0]);
        Map<String, Integer> rows = new TreeMap<>();
        for (Object item : (Iterable<?>) items) {
            String name = key.of(item).toString();
            int value = (Integer) size.of(item);
            // An air stack is the shared empty stack, which has no components to answer from.
            int onStack = name.equals("minecraft:air") ? value : (Integer) stackSize.of(stack.of(item));
            if (value != onStack) throw new IllegalStateException(name + ": item size " + value + " differs from its default stack size " + onStack);
            if (rows.put(name, value) != null) throw new IllegalStateException("Duplicate item " + name);
        }
        StringBuilder out = new StringBuilder("{\"items\":{");
        for (Map.Entry<String, Integer> row : rows.entrySet())
            out.append(out.charAt(out.length() - 1) == '{' ? "\n" : ",\n").append('"').append(row.getKey()).append("\":").append(row.getValue());
        Files.write(Paths.get(args[1]), out.append("\n}}\n").toString().getBytes(StandardCharsets.UTF_8));
        OUT.println("measured items=" + rows.size());
    }
}
