using System.Globalization;
using System.Text.Json;
using Umpk.Game.Inventory;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Nbt;
using Umpk.Text;
using Xunit;

namespace Umpk.IntegrationTests;

public sealed partial class ServerContentSweepLiveTests
{
    private const int FirstTemporarySlot = 9;

    /// <summary>Gives every item of the version, a full player inventory at a time, and compares id, count and components with the server's saved inventory.</summary>
    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task EveryItem(string versionName, int protocol)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        CancellationToken ct = timeout.Token;
        const int batch = 36;
        string[][] batches = [];
        await using ServerContentSweep sweep = await ServerContentSweep.StartAsync(
            output, versionName, protocol, 1, "items", ct,
            reports =>
            {
                var files = new Dictionary<string, string>(StringComparer.Ordinal);
                batches = [.. reports.Registry("item").Select(static i => i.Name).Where(static n => n != "minecraft:air").Chunk(batch)];
                for (int b = 0; b < batches.Length; b++)
                    files[$"function/items_{b}.mcfunction"] = string.Join('\n', batches[b].Select((item, slot) =>
                        Invariant($"item replace entity {ServerContentSweep.Username} container.{slot} with {item} {Count(reports, item, slot)}")));

                return files;
            });
        IReadOnlyDictionary<string, int> ids = sweep.Reports.Registry("item").ToDictionary(static i => i.Name, static i => i.Id, StringComparer.Ordinal);
        sweep.Note($"items={ids.Count} batches={batches.Length}");

        var stackSizes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        for (int b = 0; b < batches.Length; b++)
        {
            string[] items = batches[b];
            await sweep.StepAsync($"items {b}", async () =>
            {
                await sweep.CommandAsync($"clear {ServerContentSweep.Username}", ct);
                await sweep.CommandAsync($"function sweep:items_{b}", ct);
                await CompareInventoryAsync(sweep, items, ids, stackSizes, "slot update", ct);

                // A join sends the whole inventory in one packet.
                if (b % 12 == 0)
                {
                    await sweep.ReconnectAsync(ct);
                    await CompareInventoryAsync(sweep, items, ids, stackSizes, "whole inventory", ct);
                }
            }, ct);
        }

        sweep.Check(stackSizes.Count == 0, "max stack size", () => $"{stackSizes.Count} items: {string.Join(", ", stackSizes.Values)}");
        sweep.Finish();

        static int Count(VanillaReports reports, string item, int slot)
        {
            int max = MaxStackSize(reports, item);
            return max == 1 ? 1 : 1 + ((slot * 7) % max);
        }
    }

    private static int MaxStackSize(VanillaReports reports, string item) =>
        reports.ItemComponents(item).TryGetProperty("minecraft:max_stack_size", out JsonElement size) ? size.GetInt32() : 1;

    private static async Task CompareInventoryAsync(
        ServerContentSweep sweep, string[] items, IReadOnlyDictionary<string, int> ids, SortedDictionary<string, string> stackSizes, string source, CancellationToken ct)
    {
        var saved = (NbtList)(await sweep.DataGetAsync($"entity {ServerContentSweep.Username} Inventory", ct)
            ?? throw new InvalidOperationException("The server did not print the inventory.\n" + sweep.Tail()));
        ItemStack[] slots = await sweep.ReadAsync(static s => s.Inventory.PlayerSlots.ToArray(), ct);
        sweep.CheckEqual(items.Length, saved.Count, "server inventory size");
        foreach (NbtCompound server in saved.Cast<NbtCompound>())
        {
            int slot = server.GetInt("Slot");
            string id = server.GetString("id");
            ItemStack client = slots[slot < 9 ? 36 + slot : slot];
            sweep.Check(items[slot] == id, "server item", () => $"slot {slot}: asked for {items[slot]}, has {id}");
            if (client.IsEmpty)
            {
                sweep.Problem("item missing after " + source, $"{id} x{server.GetInt("count")}");
                continue;
            }

            sweep.Check(client.Item.Id.ToString() == id && client.Item.NetworkId == ids[id], "item id", () => $"server {id}#{ids[id]}, client {client.Item}");
            sweep.Check(client.Count == server.GetInt("count"), "item count", () => $"{id}: server {server.GetInt("count")}, client {client.Count}");
            string[] expected = [.. (server.GetCompound("components")?.Keys ?? []).Order(StringComparer.Ordinal)];
            string[] actual = [.. client.Components.Patch.Select(static e => (e.IsRemoval ? "!" : string.Empty) + e.Type.Id).Order(StringComparer.Ordinal)];
            sweep.Check(expected.SequenceEqual(actual), "item component patch", () => $"{id}: server [{string.Join(',', expected)}], client [{string.Join(',', actual)}]");
            int max = MaxStackSize(sweep.Reports, id);
            if (client.MaxStackSize != max)
                stackSizes.TryAdd(id, $"{id["minecraft:".Length..]} {max} not {client.MaxStackSize}");

        }
    }

    /// <summary>One component value: the SNBT the server parses, and what the client must read from it.</summary>
    private sealed record ComponentCase(string Component, string Value, string Expected, Func<ItemStack, ServerContentSweep, string>? Read, string Item = "minecraft:stick", int From = 0);

    /// <summary>Sets every item component the server can set: first the values the version's own items carry, then hand-written values that use every field. A component without a network form is listed.</summary>
    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task EveryItemComponent(string versionName, int protocol)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        CancellationToken ct = timeout.Token;
        await using ServerContentSweep sweep = await ServerContentSweep.StartAsync(output, versionName, protocol, 2, "components", ct);
        var received = new HashSet<string>(StringComparer.Ordinal);
        var refused = new Dictionary<string, string>(StringComparer.Ordinal);
        var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var hashed = new SortedSet<string>(StringComparer.Ordinal);

        // The control for the click check below: a plain stack needs no correction.
        await sweep.StepAsync("click a plain stack", async () =>
        {
            await sweep.CommandAsync(Invariant($"item replace entity {ServerContentSweep.Username} container.{FirstTemporarySlot} with minecraft:stick 5"), ct);
            int before = Corrections();
            await sweep.Client.Actions.Inventory.ClickAsync(new ClickAction.Pickup(FirstTemporarySlot, MouseButton.Left), ct);
            await sweep.BarrierAsync(ct);
            sweep.CheckEqual(before, Corrections(), "correction of a plain stack");

            // The server agreed with the click and sent nothing. Its next cursor update is a new value, also when it equals the cursor before the click.
            await sweep.CommandAsync($"item replace entity {ServerContentSweep.Username} player.cursor with minecraft:air", ct);
            sweep.CheckEqual("empty", await sweep.ReadAsync(static s => Stack(s.Inventory.Cursor), ct), "cursor the server emptied after a click");
            await sweep.Client.Actions.Inventory.ClickAsync(new ClickAction.Pickup(FirstTemporarySlot, MouseButton.Left), ct);
            await sweep.BarrierAsync(ct);
            await sweep.CommandAsync($"clear {ServerContentSweep.Username}", ct);
        }, ct);

        foreach ((string component, string value) in DefaultValues(sweep.Reports))
            await sweep.StepAsync("default " + component, () => SetAsync(new ComponentCase(component, value, string.Empty, null)), ct);

        foreach (ComponentCase row in ComponentCases(sweep).Where(c => c.From <= protocol))
            await sweep.StepAsync("value " + row.Component, () => SetAsync(row), ct);

        // A removal carries the component id without a value, so it must work for every component with a default.
        foreach (string component in sweep.Reports.ItemComponents("minecraft:diamond_sword").EnumerateObject().Select(static p => p.Name))
            await sweep.StepAsync("removal " + component, async () =>
            {
                string log = await sweep.CommandAsync(Invariant($"item replace entity {ServerContentSweep.Username} container.{FirstTemporarySlot} with minecraft:diamond_sword[!{component}]"), ct);
                if (!log.Contains("Replaced", StringComparison.Ordinal))
                {
                    sweep.Note($"removal of {component} refused: {log.Trim()}");
                    return;
                }

                string patch = await sweep.ReadAsync(static s => Patch(s.Inventory.PlayerSlots[FirstTemporarySlot]), ct);
                sweep.CheckEqual("!" + component, patch, "removal of " + component);
            }, ct);

        sweep.Note($"click hash accepted: {string.Join(' ', hashed)}");
        sweep.Check(hashes.Count == 0, "click hash", () => $"{hashes.Count} components: {string.Join("; ", hashes.Select(static h => $"{h.Key}={h.Value}"))}");
        string[] all = [.. sweep.Reports.Registry("data_component_type").Select(static c => c.Name)];
        string[] missing = [.. all.Where(c => !received.Contains(c))];
        sweep.Note($"components={all.Length} received with a value={received.Count} not received ({missing.Length}): {string.Join(' ', missing)}");
        foreach ((string component, string why) in refused)
            sweep.Note($"server refused {component}: {why}");

        // These two have no codec that a command could use: DataComponents registers them without a persistent form.
        string[] unsettable = ["minecraft:creative_slot_lock", "minecraft:additional_trade_cost", "minecraft:map_post_processing"];
        foreach (string component in missing.Except(unsettable))
            sweep.Problem("component never reached the client: " + component, refused.GetValueOrDefault(component, "the server accepted it"));

        sweep.Finish();

        int Corrections() => sweep.SeenCount("play/container_set_slot") + sweep.SeenCount("play/container_set_content") + sweep.SeenCount("play/set_cursor_item") + sweep.SeenCount("play/set_player_inventory");

        async Task SetAsync(ComponentCase row)
        {
            await sweep.CommandAsync(Invariant($"item replace entity {ServerContentSweep.Username} container.{FirstTemporarySlot} with minecraft:air"), ct);
            string log = await sweep.CommandAsync(Invariant($"item replace entity {ServerContentSweep.Username} container.{FirstTemporarySlot} with {row.Item}[{row.Component}={row.Value}]"), ct);
            if (!log.Contains("Replaced", StringComparison.Ordinal))
            {
                refused[row.Component] = $"{row.Value} -> {log.Trim()}";
                if (row.Read is not null)
                    sweep.Problem("server refused the test value of " + row.Component, $"{row.Value} -> {log.Trim()}");

                return;
            }

            ItemStack stack = await sweep.ReadAsync(static s => s.Inventory.PlayerSlots[FirstTemporarySlot], ct);
            bool present = !stack.IsEmpty && stack.Components.Patch.Any(e => !e.IsRemoval && e.Type.Id.ToString() == row.Component);

            // The server leaves a value out of the patch when it equals the item's default.
            string saved = await sweep.DataGetTextAsync(Invariant($"entity {ServerContentSweep.Username} Inventory[{{Slot:{FirstTemporarySlot}b}}].components"), ct) ?? string.Empty;
            string expected = string.Join(',', CompoundKeys(saved).Order(StringComparer.Ordinal));
            sweep.Check(!stack.IsEmpty, "stack lost with " + row.Component, () => row.Value);
            if (stack.IsEmpty)
                return;

            sweep.CheckEqual(expected, Patch(stack), "patch of " + row.Component);
            if (present)
                received.Add(row.Component);

            // A click sends a hash of the stack the client predicts. The server corrects the client only when the hash differs from its own stack.
            int corrections = Corrections();
            await sweep.Client.Actions.Inventory.ClickAsync(new ClickAction.Pickup(FirstTemporarySlot, MouseButton.Left), ct);
            await sweep.BarrierAsync(ct);
            if (Corrections() != corrections)
                hashes.TryAdd(row.Component, row.Value);
            else
                hashed.Add(row.Component);

            // The stack goes back into its slot, so that the cursor is empty before the next command.
            await sweep.Client.Actions.Inventory.ClickAsync(new ClickAction.Pickup(FirstTemporarySlot, MouseButton.Left), ct);
            await sweep.BarrierAsync(ct);
            await sweep.CommandAsync($"clear {ServerContentSweep.Username}", ct);

            if (row.Read is not null)
                sweep.CheckEqual(row.Expected, row.Read(stack, sweep), "value of " + row.Component);

        }
    }

    /// <summary>The names of the outermost members of a printed compound. The lists of a component can mix types, which the NBT model of the library does not hold.</summary>
    private static List<string> CompoundKeys(string snbt)
    {
        var keys = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < snbt.Length; i++)
            switch (snbt[i])
            {
                case '"' or '\'':
                    char quote = snbt[i];
                    while (snbt[++i] != quote)
                        if (snbt[i] == '\\')
                            i++;

                    break;
                case '{' or '[':
                    if (++depth == 1)
                        start = i + 1;

                    break;
                case '}' or ']':
                    depth--;
                    break;
                case ',' when depth == 1:
                    start = i + 1;
                    break;
                case ':' when depth == 1:
                    keys.Add(snbt[start..i].Trim('"'));
                    break;
                default:
                    break;
            }

        return keys;
    }

    /// <summary>The name behind the synthetic id that the component model gives a registry reference, such as <c>umpk:effect_3</c>: the number is the entry's network id.</summary>
    private static string Named(IReadOnlyList<string> registry, Identifier id) =>
        id.Namespace == "umpk" && int.TryParse(id.Path[(id.Path.LastIndexOf('_') + 1)..], CultureInfo.InvariantCulture, out int index) && index < registry.Count ? registry[index] : id.ToString();

    private static string[] Names(ServerContentSweep sweep, string registry) => [.. sweep.Reports.Registry(registry).OrderBy(static e => e.Id).Select(static e => e.Name)];

    private static string Patch(ItemStack stack) =>
        string.Join(',', stack.Components.Patch.Select(static e => (e.IsRemoval ? "!" : string.Empty) + e.Type.Id).Order(StringComparer.Ordinal));

    /// <summary>The distinct component values the items of the version have by default. A few per component are enough where every item has its own.</summary>
    private static IEnumerable<(string Component, string Value)> DefaultValues(VanillaReports reports)
    {
        var values = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach ((string item, int _) in reports.Registry("item"))
            foreach (JsonProperty component in reports.ItemComponents(item).EnumerateObject())
            {
                HashSet<string> seen = values.TryGetValue(component.Name, out HashSet<string>? known) ? known : values[component.Name] = new(StringComparer.Ordinal);
                int limit = component.Name is "minecraft:item_model" or "minecraft:item_name" or "minecraft:dispense_behavior" or "minecraft:max_damage" or "minecraft:compostable" ? 2 : 6;
                if (seen.Count < limit)
                    seen.Add(JsonSerializer.Serialize(component.Value));

            }

        return values.OrderBy(static v => v.Key, StringComparer.Ordinal).SelectMany(static v => v.Value.Select(value => (v.Key, value)));
    }

    private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Effects(ServerContentSweep sweep, IReadOnlyList<MobEffectDetail>? effects) => string.Join(
        ';', (effects ?? []).Select(e => $"{Named(Names(sweep, "mob_effect"), e.Effect)} {e.Amplifier} {e.Duration} {e.Ambient} {e.ShowParticles} {e.ShowIcon}"));

    private static string Explosion(FireworkExplosion e) =>
        $"{e.Shape} {string.Join('+', e.Colors)} {string.Join('+', e.FadeColors)} {e.HasTrail} {e.HasTwinkle}";

    private static string Sound(ServerContentSweep sweep, SoundEventRef? sound) => sound is null ? "none"
        : sound.RegistryId is { } id ? sweep.Reports.Registry("sound_event").FirstOrDefault(s => s.Id == id).Name ?? $"#{id}"
        : $"{sound.SoundId} {(sound.FixedRange is { } range ? F(range) : "-")}";

    private static string Holders(ServerContentSweep sweep, string registry, HolderSetRef? set) => set is null ? "none"
        : set.Tag is { } tag ? "#" + tag
        : string.Join('+', set.Ids.Select(id => sweep.Reports.Registry(registry).FirstOrDefault(s => s.Id == id).Name ?? $"#{id}"));

    private static string Consumed(ServerContentSweep sweep, IReadOnlyList<ConsumeEffectEntry> effects) => string.Join('|', effects.Select(e =>
        $"{sweep.Reports.Registry("consume_effect_type").FirstOrDefault(t => t.Id == e.TypeId).Name}:{Effects(sweep, e.ApplyEffects)}:{F(e.Probability)}:{Holders(sweep, "mob_effect", e.RemoveEffects)}:{F(e.TeleportDiameter)}:{Sound(sweep, e.Sound)}"));

    private static string Stack(ItemStack stack) => stack.IsEmpty ? "empty" : $"{stack.Count} {stack.Item.Id}{(stack.Components.HasNoPatch ? string.Empty : "{" + Patch(stack) + "}")}";

    private static string Text(Component text)
    {
        Style s = text.Style;
        string own = text.Content switch
        {
            TextContent t => t.Text,
            TranslatableContent t => $"<{t.Key}|{t.Fallback}|{string.Join(',', t.Args.Select(Text))}>",
            KeybindContent k => $"<key {k.Keybind}>",
            ScoreContent c => $"<score {c.Name} {c.Objective}>",
            SelectorContent c => $"<selector {c.Pattern}>",
            _ => $"<{text.Content.TypeName}>",
        };
        string style = string.Join(',', new[]
        {
            s.Color is { } color ? color.Serialize() : null,
            Flag(s.Bold, "bold"), Flag(s.Italic, "italic"), Flag(s.Underlined, "underlined"), Flag(s.Strikethrough, "strikethrough"), Flag(s.Obfuscated, "obfuscated"),
            s.Insertion is { } insertion ? "insertion=" + insertion : null,
            s.Font is { } font ? "font=" + font : null,
            s.ClickEvent is { } click ? $"click={click.Action}:{click.Value}" : null,
            s.HoverEvent switch
            {
                HoverShowText hover => $"hover=text:{Text(hover.Text)}",
                HoverShowItem hover => $"hover=item:{hover.ItemId} {hover.Count}",
                HoverShowEntity hover => $"hover=entity:{hover.EntityType} {hover.Id} {(hover.Name is null ? "-" : Text(hover.Name))}",
                _ => null,
            },
        }.OfType<string>());
        return own + (style.Length == 0 ? string.Empty : $"({style})") + string.Concat(text.Children.Select(static c => "/" + Text(c)));

        static string? Flag(bool? value, string name) => value is null ? null : value.Value ? name : "!" + name;
    }

    private static T Get<T>(ItemStack stack, DataComponentType<T> type)
        where T : class => stack.Components.Get(type) ?? throw new InvalidOperationException($"The client stack has no {type.Id}.");

    private static IEnumerable<ComponentCase> ComponentCases(ServerContentSweep sweep)
    {
        const string stew = "{id:\"minecraft:speed\",amplifier:3,duration:400,ambient:true,show_particles:false,show_icon:true}";

        static ComponentCase Row(string component, string value, string expected, Func<ItemStack, string>? read, int from = 0) =>
            new(Minecraft(component), value, expected, read is null ? null : (s, _) => read(s), From: from);

        static ComponentCase RowS(string component, string value, string expected, Func<ItemStack, ServerContentSweep, string> read, int from = 0) =>
            new(Minecraft(component), value, expected, read, From: from);

        // Registered without a typed value in UMPK's public model: the frame must still decode and the component must be in the patch.
        static ComponentCase Present(string component, string value, int from = 0) =>
            new(Minecraft(component), value, "present", (s, _) => s.Components.Patch.Any(e => e.Type.Id.Path == component && !e.IsRemoval) ? "present" : "absent", From: from);

        yield return Row("custom_data", "{a:1b,b:[I;1,2],c:{d:\"x\"},e:[1.5d,2.5d]}", "{a:1b,b:[I;1,2],c:{d:\"x\"},e:[1.5d,2.5d]}", static s => Get(s, DataComponents.CustomData).Data.ToString()!);
        yield return Row("max_stack_size", "99", "99", static s => $"{Get(s, DataComponents.MaxStackSize).Value}");
        yield return Row("max_damage", "1234", "1234", static s => $"{Get(s, DataComponents.MaxDamage).Value}") with { Item = "minecraft:diamond_sword" };
        yield return Row("damage", "300", "300", static s => $"{Get(s, DataComponents.Damage).Value}");
        yield return Row("unbreakable", "{}", "True", static s => $"{s.Components.Has(DataComponents.Unbreakable)}");
        yield return Present("use_effects", "{can_sprint:true,interact_vibrations:false,speed_multiplier:0.75f}");
        foreach (string component in new[] { "custom_name", "item_name" })
        {
            Func<ItemStack, Component> name = component == "custom_name"
                ? static s => Get(s, DataComponents.CustomName).Name
                : static s => Get(s, DataComponents.ItemName).Name;
            yield return Row(component, "\"plain\"", "plain", s => Text(name(s)));
            yield return Row(
                component,
                "{text:\"Styled\",color:\"#12AB34\",bold:true,italic:false,underlined:true,strikethrough:true,obfuscated:false,insertion:\"ins\",font:\"minecraft:alt\",click_event:{action:\"run_command\",command:\"/say hi\"},hover_event:{action:\"show_text\",value:{text:\"tip\",color:\"red\"}}}",
                "Styled(#12AB34,bold,!italic,underlined,strikethrough,!obfuscated,insertion=ins,font=minecraft:alt,click=RunCommand:/say hi,hover=text:tip(red))",
                s => Text(name(s)));
            yield return Row(
                component,
                "{translate:\"sweep.key\",fallback:\"fb %s\",with:[\"a\",{text:\"b\",color:\"gold\"}],extra:[{keybind:\"key.jump\"},{text:\"c\",click_event:{action:\"open_url\",url:\"https://example.com/\"},hover_event:{action:\"show_item\",id:\"minecraft:stone\",count:5}}]}",
                "<sweep.key|fb %s|a,b(gold)>/<key key.jump>/c(click=OpenUrl:https://example.com/,hover=item:minecraft:stone 5)",
                s => Text(name(s)));
            yield return Row(
                component,
                "{text:\"e\",click_event:{action:\"copy_to_clipboard\",value:\"clip\"},hover_event:{action:\"show_entity\",id:\"minecraft:pig\",uuid:\"00000000-0000-0001-0000-000000000002\",name:\"Piggy\"}}",
                "e(click=CopyToClipboard:clip,hover=entity:minecraft:pig 00000000-0000-0001-0000-000000000002 Piggy)",
                s => Text(name(s)));
        }

        yield return Row("minimum_attack_charge", "0.25f", "0.25", static s => F(Get(s, DataComponents.MinimumAttackCharge).Value));
        yield return Present("damage_type", "\"minecraft:lava\"");
        yield return Row("item_model", "\"minecraft:diamond\"", "minecraft:diamond", static s => $"{Get(s, DataComponents.ItemModel).Model}");
        yield return Row("lore", "[\"one\",{text:\"two\",color:\"blue\",click_event:{action:\"suggest_command\",command:\"x\"}},[\"\",{text:\"three\",bold:true}]]", "one|two(blue,click=SuggestCommand:x)|/three(bold)", static s => string.Join('|', Get(s, DataComponents.Lore).Lines.Select(Text)));
        foreach (string rarity in new[] { "uncommon", "rare", "epic" })
            yield return Row("rarity", $"\"{rarity}\"", rarity, static s => Get(s, DataComponents.Rarity).Rarity);

        yield return Row("enchantments", "{\"minecraft:sharpness\":5,\"minecraft:mending\":1,\"minecraft:wind_burst\":255}", "minecraft:mending 1,minecraft:sharpness 5,minecraft:wind_burst 255", static s => Levels(Get(s, DataComponents.Enchantments).Enchantments));
        yield return Row("stored_enchantments", "{\"minecraft:protection\":4,\"minecraft:lunge\":2}", "minecraft:lunge 2,minecraft:protection 4", static s => Levels(Get(s, DataComponents.StoredEnchantments).Enchantments));
        foreach (string component in new[] { "can_place_on", "can_break" })
        {
            yield return RowS(component, "{blocks:\"minecraft:stone\"}", "minecraft:stone;;", (s, sw) => Predicate(s, sw, component));
            yield return RowS(component, "[{blocks:\"#minecraft:logs\",state:{axis:\"y\"}},{blocks:[\"minecraft:chest\",\"minecraft:barrel\"],nbt:{Lock:\"k\"}},{state:{age:{min:\"2\",max:\"5\"}}}]", "#minecraft:logs;axis=y;|minecraft:chest+minecraft:barrel;;{Lock:\"k\"}|none;age=2..5;", (s, sw) => Predicate(s, sw, component));
            yield return RowS(component, "{blocks:\"minecraft:chest\",components:{\"minecraft:custom_name\":\"n\"},predicates:{\"minecraft:damage\":{damage:{min:1}}}}", "minecraft:chest;;/exact=minecraft:custom_name/partial=minecraft:damage", (s, sw) => Predicate(s, sw, component));
        }

        yield return Row(
            "attribute_modifiers",
            "[{type:\"minecraft:attack_damage\",amount:7.5,id:\"sweep:a\",operation:\"add_value\",slot:\"mainhand\"},{type:\"minecraft:max_health\",amount:-0.25,id:\"sweep:b\",operation:\"add_multiplied_total\",slot:\"armor\",display:{type:\"hidden\"}},{type:\"minecraft:scale\",amount:2.0,id:\"sweep:c\",operation:\"add_multiplied_base\",display:{type:\"override\",value:{text:\"shown\",color:\"red\"}}}]",
            "minecraft:attack_damage sweep:a 7.5|minecraft:max_health sweep:b -0.25|minecraft:scale sweep:c 2",
            static s => string.Join('|', Get(s, DataComponents.AttributeModifiers).Modifiers.Select(static m => $"{m.Attribute.Id} {m.ModifierId} {F(m.Amount)}")));
        yield return Row("custom_model_data", "{floats:[1.5f,-2f],flags:[true,false],strings:[\"a\",\"b\"],colors:[16711680,255]}", "1.5+-2|True+False|a+b|16711680+255", static s =>
        {
            CustomModelDataComponent c = Get(s, DataComponents.CustomModelData);
            return $"{string.Join('+', c.Floats.Select(F))}|{string.Join('+', c.Flags)}|{string.Join('+', c.Strings)}|{string.Join('+', c.Colors.Select(static v => v & 0xFFFFFF))}";
        });
        yield return RowS("tooltip_display", "{hide_tooltip:true,hidden_components:[\"minecraft:damage\",\"minecraft:lore\"]}", "True minecraft:damage+minecraft:lore", static (s, sw) =>
        {
            TooltipDisplayComponent c = Get(s, DataComponents.TooltipDisplay);
            return $"{c.HideTooltip} {string.Join('+', c.HiddenComponents.Select(id => sw.Reports.Registry("data_component_type").First(t => t.Id == id).Name).Order(StringComparer.Ordinal))}";
        });
        yield return Row("tooltip_display", "{split_lines:false}", "False", static s => $"{Get(s, DataComponents.TooltipDisplay).SplitLines}", from: 778);
        yield return Row("repair_cost", "17", "17", static s => $"{Get(s, DataComponents.RepairCost).Value}");
        yield return Row("enchantment_glint_override", "true", "True", static s => $"{Get(s, DataComponents.EnchantmentGlintOverride).ShowGlint}");
        yield return Row("intangible_projectile", "{}", "{}", static s => $"{Get(s, DataComponents.IntangibleProjectile).Tag}");
        yield return Row("food", "{nutrition:7,saturation:1.25f,can_always_eat:true}", "7 1.25 True", static s =>
        {
            FoodComponent c = Get(s, DataComponents.Food);
            return $"{c.Nutrition} {F(c.Saturation)} {c.CanAlwaysEat}";
        });
        yield return RowS(
            "consumable",
            $"{{consume_seconds:2.5f,animation:\"drink\",sound:\"minecraft:entity.generic.drink\",has_consume_particles:false,on_consume_effects:[{{type:\"minecraft:apply_effects\",effects:[{stew}],probability:0.5f}},{{type:\"minecraft:remove_effects\",effects:[\"minecraft:poison\",\"minecraft:wither\"]}},{{type:\"minecraft:clear_all_effects\"}},{{type:\"minecraft:teleport_randomly\",diameter:24f,directional_particles:false}},{{type:\"minecraft:play_sound\",sound:{{sound_id:\"sweep:custom\",range:12f}}}}]}}",
            "2.5 minecraft:entity.generic.drink False minecraft:apply_effects:minecraft:speed 3 400 True False True:0.5:none:0:none|minecraft:remove_effects::1:minecraft:poison+minecraft:wither:0:none|minecraft:clear_all_effects::1:none:0:none|minecraft:teleport_randomly::1:none:24:none|minecraft:play_sound::1:none:0:sweep:custom 12",
            static (s, sw) =>
            {
                ConsumableComponent c = Get(s, DataComponents.Consumable);
                return $"{F(c.ConsumeSeconds)} {Sound(sw, c.Sound)} {c.HasConsumeParticles} {Consumed(sw, c.OnConsumeEffects)}";
            });
        yield return Row("consumable", "{}", sweep.Protocol >= 778 ? "False" : "True", static s => $"{Get(s, DataComponents.Consumable).HasSound}");
        yield return Row("use_remainder", "{id:\"minecraft:bowl\",count:3,components:{\"minecraft:custom_name\":\"rest\"}}", "3 minecraft:bowl{minecraft:custom_name}", static s => Stack(Get(s, DataComponents.UseRemainder).ConvertInto));
        yield return Row("use_cooldown", "{seconds:1.5f,cooldown_group:\"sweep:group\"}", "1.5 sweep:group", static s => $"{F(Get(s, DataComponents.UseCooldown).Seconds)} {Get(s, DataComponents.UseCooldown).CooldownGroup}");
        yield return RowS("damage_resistant", "{types:\"#minecraft:is_fire\"}", "#minecraft:is_fire", static (s, sw) => Holders(sw, "damage_type", Get(s, DataComponents.DamageResistant).Types));
        yield return Row("tool", "{rules:[{blocks:\"minecraft:stone\",speed:3f,correct_for_drops:true},{blocks:\"#minecraft:logs\"}],default_mining_speed:2.5f,damage_per_block:4,can_destroy_blocks_in_creative:false}", "2.5 4 False 2", static s =>
        {
            ToolComponent c = Get(s, DataComponents.Tool);
            return $"{F(c.DefaultMiningSpeed)} {c.DamagePerBlock} {c.CanDestroyBlocksInCreative} {c.Rules.Count}";
        });
        yield return Present("weapon", "{item_damage_per_attack:3,disable_blocking_for_seconds:2.5f}");
        yield return Present("attack_range", "{min_reach:1f,max_reach:6f,min_creative_reach:0.5f,max_creative_reach:7f,hitbox_margin:0.4f,mob_factor:1.5f}");
        yield return Row("enchantable", "{value:22}", "22", static s => $"{Get(s, DataComponents.Enchantable).Value}");
        yield return RowS(
            "equippable",
            "{slot:\"head\",equip_sound:{sound_id:\"sweep:equip\"},asset_id:\"minecraft:diamond\",camera_overlay:\"minecraft:misc/pumpkinblur\",allowed_entities:[\"minecraft:player\",\"minecraft:zombie\"],dispensable:false,swappable:false,damage_on_hurt:false,equip_on_interact:true,can_be_sheared:true,shearing_sound:\"minecraft:item.shears.snip\"}",
            "sweep:equip - minecraft:diamond minecraft:misc/pumpkinblur minecraft:player+minecraft:zombie False False False True True minecraft:item.shears.snip",
            static (s, sw) =>
            {
                EquippableComponent c = Get(s, DataComponents.Equippable);
                return $"{Sound(sw, c.EquipSound)} {c.AssetId} {c.CameraOverlay} {Holders(sw, "entity_type", c.AllowedEntities)} {c.Dispensable} {c.Swappable} {c.DamageOnHurt} {c.EquipOnInteract} {c.CanBeSheared} {Sound(sw, c.ShearingSound)}";
            });
        foreach (string slot in new[] { "mainhand", "offhand", "feet", "legs", "chest", "body", "saddle" })
            yield return Row("equippable", $"{{slot:\"{slot}\"}}", "True", static s => $"{s.Components.Has(DataComponents.Equippable)}");

        yield return RowS("repairable", "{items:[\"minecraft:stick\",\"minecraft:stone\"]}", "minecraft:stick+minecraft:stone", static (s, sw) => Holders(sw, "item", Get(s, DataComponents.Repairable).Items));
        yield return Row("glider", "{}", "True", static s => $"{s.Components.Has(DataComponents.Glider)}");
        yield return Row("tooltip_style", "\"sweep:style\"", "sweep:style", static s => $"{Get(s, DataComponents.TooltipStyle).Style}");
        yield return RowS("death_protection", $"{{death_effects:[{{type:\"minecraft:clear_all_effects\"}},{{type:\"minecraft:apply_effects\",effects:[{stew}]}}]}}", "minecraft:clear_all_effects::1:none:0:none|minecraft:apply_effects:minecraft:speed 3 400 True False True:1:none:0:none", static (s, sw) => Consumed(sw, Get(s, DataComponents.DeathProtection).DeathEffects));
        yield return Present("blocks_attacks", "{block_delay_seconds:0.25f,disable_cooldown_scale:2f,damage_reductions:[{horizontal_blocking_angle:60f,type:\"#minecraft:is_fire\",base:1f,factor:0.5f},{base:0f,factor:1f}],item_damage:{threshold:3f,base:1f,factor:1f},bypassed_by:\"#minecraft:bypasses_shield\",block_sound:\"minecraft:item.shield.block\",disabled_sound:{sound_id:\"sweep:broken\"}}");
        yield return Row("piercing_weapon", "{deals_knockback:false,dismounts:true,sound:\"minecraft:item.shears.snip\",hit_sound:{sound_id:\"sweep:hit\",range:4f}}", "True", static s => $"{s.Components.Has(DataComponents.PiercingWeapon)}");
        yield return Present("kinetic_weapon", "{contact_cooldown_ticks:5,delay_ticks:3,dismount_conditions:{max_duration_ticks:20,min_speed:1f,min_relative_speed:2f},knockback_conditions:{max_duration_ticks:30},damage_conditions:{max_duration_ticks:40},forward_movement:0.5f,damage_multiplier:2f,sound:\"minecraft:item.shears.snip\",hit_sound:\"minecraft:item.shears.snip\"}");
        yield return Present("attack_animation", "{type:\"stab\",duration:11}");
        yield return Present("interact_animation", "{type:\"none\",duration:3}");
        yield return Present("block_transformer", "\"minecraft:axe\"");
        yield return Present("villager_food", "{nutrition:6}");
        yield return Present("dispense_behavior", "\"minecraft:tnt\"", from: 778);
        yield return Row("dye", "\"magenta\"", "magenta", static s => Get(s, DataComponents.Dye).Color);
        yield return Row("dyed_color", "1193046", "1193046", static s => $"{Get(s, DataComponents.DyedColor).Rgb & 0xFFFFFF}");
        yield return Row("map_id", "4321", "4321", static s => $"{Get(s, DataComponents.MapId).Id}");
        yield return Row("map_decorations", "{m:{type:\"minecraft:red_x\",x:1.5d,z:-2.5d,rotation:90f}}", "{m:{rotation:90.0f,type:\"minecraft:red_x\",x:1.5d,z:-2.5d}}", static s => Sorted(Get(s, DataComponents.MapDecorations).Tag));
        yield return Row("charged_projectiles", "[{id:\"minecraft:arrow\"},{id:\"minecraft:firework_rocket\",count:2,components:{\"minecraft:fireworks\":{flight_duration:2}}}]", "1 minecraft:arrow|2 minecraft:firework_rocket{minecraft:fireworks}", static s => string.Join('|', Get(s, DataComponents.ChargedProjectiles).Projectiles.Select(Stack)));
        yield return Row("bundle_contents", "[{id:\"minecraft:stone\",count:12},{id:\"minecraft:bundle\",components:{\"minecraft:bundle_contents\":[{id:\"minecraft:dirt\"}]}}]", "12 minecraft:stone|1 minecraft:bundle{minecraft:bundle_contents}", static s => string.Join('|', Get(s, DataComponents.BundleContents).Items.Select(Stack)));
        yield return RowS("potion_contents", $"{{potion:\"minecraft:strong_healing\",custom_color:4660,custom_effects:[{stew},{{id:\"minecraft:blindness\",duration:-1}}],custom_name:\"cn\"}}", "minecraft:strong_healing 4660 minecraft:speed 3 400 True False True;minecraft:blindness 0 -1 False True True cn", static (s, sw) =>
        {
            PotionContentsComponent c = Get(s, DataComponents.PotionContents);
            return $"{(c.PotionId is { } potion ? Named(Names(sw, "potion"), potion) : "-")} {c.CustomColor} {Effects(sw, c.CustomEffects)} {c.CustomName}";
        });
        yield return Row("potion_duration_scale", "0.125f", "0.125", static s => F(Get(s, DataComponents.PotionDurationScale).Scale));
        yield return RowS("suspicious_stew_effects", "[{id:\"minecraft:night_vision\",duration:55},{id:\"minecraft:saturation\"}]", "minecraft:night_vision 55|minecraft:saturation 160", static (s, sw) => string.Join('|', Get(s, DataComponents.SuspiciousStewEffects).Effects.Select(e => $"{Named(Names(sw, "mob_effect"), e.Effect)} {e.Duration}")));
        yield return Row("writable_book_content", "{pages:[\"first\",{raw:\"second\",filtered:\"***\"}]}", "first -|second ***", static s => string.Join('|', Get(s, DataComponents.WritableBookContent).Pages.Select(static p => $"{p.Raw} {p.Filtered ?? "-"}")));
        yield return Row("written_book_content", "{title:{raw:\"Title\",filtered:\"T\"},author:\"Someone\",generation:2,pages:[{text:\"p1\",color:\"red\",click_event:{action:\"change_page\",page:2}},{raw:\"p2\",filtered:\"f2\"}],resolved:true}", "Title T Someone 2 True p1(red,click=ChangePage:2) -|p2 f2", static s =>
        {
            WrittenBookContentComponent c = Get(s, DataComponents.WrittenBookContent);
            return $"{c.Title} {c.FilteredTitle} {c.Author} {c.Generation} {c.Resolved} {string.Join('|', c.Pages.Select(static p => $"{Text(p.Raw)} {(p.Filtered is null ? "-" : Text(p.Filtered))}"))}";
        });
        yield return RowS("trim", "{material:\"minecraft:gold\",pattern:\"minecraft:silence\"}", "minecraft:gold minecraft:silence", static (s, sw) => $"{Named(sw.Reports.DataPackEntries("trim_material"), Get(s, DataComponents.Trim).Material)} {Named(sw.Reports.DataPackEntries("trim_pattern"), Get(s, DataComponents.Trim).Pattern)}");
        yield return Row("debug_stick_state", "{\"minecraft:oak_log\":\"axis\"}", "{\"minecraft:oak_log\":\"axis\"}", static s => $"{Get(s, DataComponents.DebugStickState).Tag}");
        yield return RowS("entity_data", "{id:\"minecraft:pig\",Health:3f}", "minecraft:pig {Health:3.0f}", static (s, sw) => $"{sw.Reports.Registry("entity_type").First(t => t.Id == Get(s, DataComponents.EntityData).TypeId).Name} {Get(s, DataComponents.EntityData).Data}");
        yield return Row("bucket_entity_data", "{Health:2f}", "{Health:2.0f}", static s => $"{Get(s, DataComponents.BucketEntityData).Data}");
        yield return RowS("block_entity_data", "{id:\"minecraft:chest\",Lock:{}}", "minecraft:chest {Lock:{}}", static (s, sw) => $"{sw.Reports.Registry("block_entity_type").First(t => t.Id == Get(s, DataComponents.BlockEntityData).TypeId).Name} {Get(s, DataComponents.BlockEntityData).Data}");
        yield return Row("instrument", "\"minecraft:seek_goat_horn\"", "True", static s => $"{Get(s, DataComponents.Instrument).HolderId is not null}");
        yield return Present("provides_trim_material", "\"minecraft:emerald\"");
        yield return Row("ominous_bottle_amplifier", "3", "3", static s => $"{Get(s, DataComponents.OminousBottleAmplifier).Amplifier}");
        yield return Row("jukebox_playable", "\"minecraft:creator\"", "True", static s => $"{Get(s, DataComponents.JukeboxPlayable).HolderId is not null}");
        yield return Present("provides_banner_patterns", "\"#minecraft:pattern_item/globe\"");
        yield return Row("recipes", "[\"minecraft:oak_planks\",\"minecraft:chest\"]", "[\"minecraft:oak_planks\",\"minecraft:chest\"]", static s => $"{Get(s, DataComponents.Recipes).Tag}");
        yield return Row("lodestone_tracker", "{target:{pos:[I;10,-20,30],dimension:\"minecraft:the_nether\"},tracked:false}", "minecraft:the_nether 10 -20 30 False", static s =>
        {
            LodestoneTrackerComponent c = Get(s, DataComponents.LodestoneTracker);
            return $"{c.Dimension} {c.Position?.X} {c.Position?.Y} {c.Position?.Z} {c.Tracked}";
        });
        foreach (string shape in new[] { "small_ball", "large_ball", "star", "creeper", "burst" })
            yield return Row("firework_explosion", $"{{shape:\"{shape}\",colors:[I;1,2],fade_colors:[I;3],has_trail:true,has_twinkle:true}}", $"{shape} 1+2 3 True True", static s => Explosion(Get(s, DataComponents.FireworkExplosion).Explosion));

        yield return Row("fireworks", "{flight_duration:3,explosions:[{shape:\"star\",colors:[I;255]},{shape:\"burst\",has_twinkle:true}]}", "3 star 255  False False|burst   False True", static s => $"{Get(s, DataComponents.Fireworks).FlightDuration} {string.Join('|', Get(s, DataComponents.Fireworks).Explosions.Select(Explosion))}");
        yield return Row("profile", "{name:\"SweepHead\",id:[I;1,2,3,4],properties:[{name:\"textures\",value:\"dmFsdWU=\",signature:\"c2ln\"}]}", "SweepHead 00000001-0000-0002-0000-000300000004 textures=dmFsdWU=/c2ln", static s => Profile(Get(s, DataComponents.Profile).Profile));
        yield return Row("profile", "{name:\"Partial\",texture:\"minecraft:entity/player/wide/steve\",model:\"slim\"}", "Partial  ;minecraft:entity/player/wide/steve True", static s => Profile(Get(s, DataComponents.Profile).Profile) + $";{Get(s, DataComponents.Profile).Profile.SkinPatch?.Body} {Get(s, DataComponents.Profile).Profile.SkinPatch?.SlimModel}");
        yield return Row("note_block_sound", "\"sweep:note\"", "sweep:note", static s => $"{Get(s, DataComponents.NoteBlockSound).Sound}");
        yield return RowS("banner_patterns", "[{pattern:\"minecraft:creeper\",color:\"lime\"},{pattern:{asset_id:\"sweep:pattern\",translation_key:\"sweep.pattern\"},color:\"black\"}]", "minecraft:creeper lime|sweep:pattern black", static (s, sw) => string.Join('|', Get(s, DataComponents.BannerPatterns).Layers.Select(l => $"{l.AssetId?.ToString() ?? Named(sw.Reports.DataPackEntries("banner_pattern"), l.Pattern)} {l.Color}")));
        yield return Row("base_color", "\"light_blue\"", "light_blue", static s => Get(s, DataComponents.BaseColor).Color);
        yield return Row("pot_decorations", "{back:{id:\"minecraft:brick\"},front:{id:\"minecraft:heart_pottery_sherd\",count:1}}", "1 minecraft:brick|empty|empty|1 minecraft:heart_pottery_sherd", static s => string.Join('|', (Get(s, DataComponents.PotDecorations).FaceStacks ?? []).Select(Stack)));
        yield return Row("container", "[{slot:0,item:{id:\"minecraft:stone\",count:3}},{slot:26,item:{id:\"minecraft:diamond_sword\",components:{\"minecraft:damage\":5}}}]", "0 3 minecraft:stone|26 1 minecraft:diamond_sword{minecraft:damage}", static s => string.Join('|', Get(s, DataComponents.Container).Items.Where(static i => !i.Item.IsEmpty).Select(static i => $"{i.Slot} {Stack(i.Item)}")));
        yield return Row("block_state", "{facing:\"east\",lit:\"true\"}", "facing=east,lit=true", static s => string.Join(',', Get(s, DataComponents.BlockState).Properties.OrderBy(static p => p.Key, StringComparer.Ordinal).Select(static p => $"{p.Key}={p.Value}")));
        yield return RowS("bees", "[{entity_data:{id:\"minecraft:bee\",Health:4f},ticks_in_hive:7,min_ticks_in_hive:600}]", "minecraft:bee {Health:4.0f} 7 600", static (s, sw) => string.Join('|', Get(s, DataComponents.Bees).Occupants.Select(b => $"{sw.Reports.Registry("entity_type").First(t => t.Id == b.EntityTypeId).Name} {b.EntityData} {b.TicksInHive} {b.MinTicksInHive}")));
        yield return Row("sulfur_cube_content", "{id:\"minecraft:tnt\",count:1}", "1 minecraft:tnt", static s => Stack(Get(s, DataComponents.SulfurCubeContent).AbsorbedBlockItemStack));
        yield return Row("lock", "{items:\"minecraft:stick\"}", "{items:\"minecraft:stick\"}", static s => $"{Get(s, DataComponents.Lock).Tag}");
        yield return Row("container_loot", "{loot_table:\"minecraft:chests/igloo_chest\",seed:99L}", "{loot_table:\"minecraft:chests/igloo_chest\",seed:99L}", static s => Sorted(Get(s, DataComponents.ContainerLoot).Tag));
        yield return Present("break_sound", "\"minecraft:item.shears.snip\"");
        yield return Present("compostable", "{layers:2}");
        yield return Present("cooking_fuel", "{burn_time:200,speed_multiplier:1.5f}");
        yield return Present("brewing_fuel", "{uses:7,speed_multiplier:2f}");
        yield return Present("mob_visibility", "{targeting_entity_types:\"minecraft:zombie\",visibility:0.5f}");
        foreach ((string component, string value) in new[]
        {
            ("villager/variant", "minecraft:swamp"), ("wolf/variant", "minecraft:rusty"), ("wolf/sound_variant", "minecraft:grumpy"), ("fox/variant", "snow"),
            ("salmon/size", "large"), ("parrot/variant", "green"), ("tropical_fish/pattern", "betty"), ("mooshroom/variant", "brown"), ("rabbit/variant", "salt"),
            ("pig/variant", "minecraft:cold"), ("pig/sound_variant", "minecraft:big"), ("cow/variant", "minecraft:warm"), ("cow/sound_variant", "minecraft:moody"),
            ("chicken/variant", "minecraft:cold"), ("chicken/sound_variant", "minecraft:picky"), ("zombie_nautilus/variant", "minecraft:warm"), ("frog/variant", "minecraft:cold"),
            ("horse/variant", "gray"), ("painting/variant", "minecraft:kebab"), ("llama/variant", "brown"), ("axolotl/variant", "blue"), ("cat/variant", "minecraft:jellie"),
            ("cat/sound_variant", "minecraft:royal"), ("provides_pottery_pattern", "minecraft:heart"),
        })
            yield return Present(component, $"\"{value}\"");

        foreach ((string component, DataComponentType<DyeColorValueComponent> key) in new[]
        {
            ("wolf/collar", DataComponents.WolfCollar), ("tropical_fish/base_color", DataComponents.TropicalFishBaseColor), ("tropical_fish/pattern_color", DataComponents.TropicalFishPatternColor),
            ("cat/collar", DataComponents.CatCollar), ("sheep/color", DataComponents.SheepColor), ("shulker/color", DataComponents.ShulkerColor),
        })
            yield return Row(component, "\"pink\"", "pink", s => Get(s, key).Color);

        yield return Present("cushion/color", "\"pink\"");
        foreach (string side in new[] { "sign_text_front", "sign_text_back" })
            yield return Present(side, "{messages:[\"a\",{text:\"b\",color:\"red\"},\"\",\"d\"],color:\"cyan\",has_glowing_text:true}");

        yield return Present("waxed", "{}");

        static string Levels(IReadOnlyList<EnchantmentInstance> enchantments) =>
            string.Join(',', enchantments.Select(static e => $"{e.Enchantment.Id} {e.Level}").Order(StringComparer.Ordinal));

        static string Profile(ResolvableProfile p) => $"{p.Name} {p.Id} {string.Join('+', p.Properties.Select(static v => $"{v.Name}={v.Value}/{v.Signature}"))}";

        static string Sorted(NbtTag tag)
        {
            if (tag is not NbtCompound compound)
                return tag.ToString()!;

            var ordered = new NbtCompound();
            foreach (string key in compound.Keys.Order(StringComparer.Ordinal))
                ordered.Put(key, compound[key]);

            return "{" + string.Join(',', ordered.Select(static p => $"{p.Key}:{Sorted(p.Value)}")) + "}";
        }

        static string Predicate(ItemStack stack, ServerContentSweep sweep, string component) => string.Join('|', Get(stack, component == "can_break" ? DataComponents.CanBreak : DataComponents.CanPlaceOn).Predicates.Select(p =>
            $"{Holders(sweep, "block", p.Blocks)};{string.Join(',', (p.Properties ?? []).Select(static m => m.Exact ? $"{m.Name}={m.Value}" : $"{m.Name}={m.MinValue}..{m.MaxValue}"))};{p.Nbt}"
            + (p.ComponentMatchers is { } m && (m.Exact.Count > 0 || m.Partial.Count > 0) ? $"/exact={string.Join('+', m.Exact.Select(static e => e.Type.Id))}/partial={string.Join('+', m.Partial.Select(static e => e.Type))}" : string.Empty)));
    }
}
