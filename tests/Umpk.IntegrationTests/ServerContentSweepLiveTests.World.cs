using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using Umpk.Client;
using Umpk.Client.Actions;
using Umpk.Client.Events;
using Umpk.Game.Entities;
using Umpk.Game.Inventory;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Game.Players;
using Umpk.Game.World;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.IntegrationTests;

public sealed partial class ServerContentSweepLiveTests
{
    private static readonly Vec3d FaceCentre = new(0.5, 0.5, 0.5);

    /// <summary>Opens every menu a block, a villager or an animal can open, and compares the slots and the block entity data with the server's.</summary>
    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task EveryMenu(string versionName, int protocol)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        CancellationToken ct = timeout.Token;
        await using ServerContentSweep sweep = await ServerContentSweep.StartAsync(output, versionName, protocol, 6, "menus", ct);
        var opened = new HashSet<string>(StringComparer.Ordinal);
        var block = new BlockPos(9, -60, 10);
        string at = $"{block.X} {block.Y} {block.Z}";

        await sweep.StepAsync("stand", async () =>
        {
            await sweep.CommandAsync($"clear {Self}", ct);
            await sweep.CommandAsync($"tp {Self} 9.5 -60 8.5 0 30", ct);
            await sweep.WaitForTerrainAsync(ct);
        }, ct);

        foreach ((string placed, string menu, int contents) in new[]
        {
            ("chest", "generic_9x3", 27), ("barrel", "generic_9x3", 27), ("dispenser", "generic_3x3", 9), ("dropper", "generic_3x3", 9), ("crafter", "crafter_3x3", 9), ("hopper", "hopper", 5),
            ("purple_shulker_box", "shulker_box", 27), ("furnace", "furnace", 3), ("smoker", "smoker", 3), ("blast_furnace", "blast_furnace", 3), ("brewing_stand", "brewing_stand", 5), ("anvil", "anvil", 0),
            ("beacon", "beacon", 0), ("crafting_table", "crafting", 0), ("enchanting_table", "enchantment", 0), ("grindstone", "grindstone", 0), ("loom", "loom", 0), ("smithing_table", "smithing", 0),
            ("cartography_table", "cartography_table", 0), ("stonecutter", "stonecutter", 0), ("copper_chest", "generic_9x3", 27),
        })
            await sweep.StepAsync("menu of " + placed, async () =>
            {
                await sweep.CommandAsync($"setblock {at} minecraft:air", ct);
                await sweep.ExpectAsync($"setblock {at} minecraft:{placed}", "Changed the block", ct);
                for (int slot = 0; slot < contents; slot++)
                    await sweep.Server.SendConsoleAsync($"item replace block {at} container.{slot} with {(placed == "brewing_stand" ? slot == 4 ? "blaze_powder" : slot == 3 ? "nether_wart" : "potion[potion_contents=water]" : $"stick[custom_name=\"{slot}\"] {slot + 1}")}", ct);

                await sweep.BarrierAsync(ct);
                await OpenAsync(block, menu);
                if (contents > 0)
                    await CompareSlotsAsync(placed);

                sweep.Note($"{placed}: properties {await sweep.ReadAsync(static s => string.Join(',', s.Inventory.Properties.OrderBy(static p => p.Key).Select(static p => $"{p.Key}={p.Value}")), ct)}");
                await CloseAsync();
            }, ct);

        await sweep.StepAsync("double chest", async () =>
        {
            await sweep.CommandAsync($"setblock {at} minecraft:air", ct);
            await sweep.CommandAsync($"setblock {at} minecraft:chest[facing=north,type=left]", ct);
            await sweep.CommandAsync($"setblock {block.X + 1} {block.Y} {block.Z} minecraft:chest[facing=north,type=right]", ct);
            await OpenAsync(block, "generic_9x6");
            await CloseAsync();
            await sweep.CommandAsync($"fill {at} {block.X + 1} {block.Y} {block.Z} minecraft:air", ct);
        }, ct);

        await sweep.StepAsync("furnace progress", async () =>
        {
            await sweep.CommandAsync($"setblock {at} minecraft:furnace", ct);
            await sweep.CommandAsync($"item replace block {at} container.0 with minecraft:raw_iron 3", ct);
            await sweep.CommandAsync($"item replace block {at} container.1 with minecraft:coal 1", ct);
            await OpenAsync(block, "furnace");
            sweep.Check(await sweep.UntilAsync(static s => s.Inventory.ContainerSlots is { } slots && slots[2].Item.Id.Path == "iron_ingot", ct, 15), "smelted item", static () => "no ingot arrived in the open furnace");
            sweep.Check(await sweep.ReadAsync(static s => s.Inventory.Properties.GetValueOrDefault(0) > 0 && s.Inventory.Properties.GetValueOrDefault(3) == 200, ct), "furnace properties", static () => "expected a burning fuel value and 200 total ticks");
            await CloseAsync();
        }, ct);

        await sweep.StepAsync("lectern and books", async () =>
        {
            const string book = "written_book[written_book_content={title:\"T\",author:\"A\",pages:[\"one\",\"two\",\"three\"]}]";
            await sweep.CommandAsync($"setblock {at} minecraft:air", ct);
            await sweep.CommandAsync($"setblock {at} minecraft:lectern[has_book=true]{{Book:{{id:\"minecraft:written_book\",count:1,components:{{\"minecraft:written_book_content\":{{title:\"T\",author:\"A\",pages:[\"one\",\"two\",\"three\"]}}}}}},Page:1}}", ct);
            await OpenAsync(block, "lectern");
            sweep.CheckEqual(1, await sweep.ReadAsync(static s => s.Inventory.Properties.GetValueOrDefault(0, -1), ct), "lectern page");
            sweep.CheckEqual("one|two|three", await sweep.ReadAsync(static s => string.Join('|', (s.Inventory.ContainerSlots?[0].Components.Get(DataComponents.WrittenBookContent)?.Pages ?? []).Select(static p => Text(p.Raw))), ct), "lectern book");
            await sweep.Client.Actions.Inventory.ClickContainerButtonAsync(2, null, ct);
            sweep.Check(await sweep.UntilAsync(static s => s.Inventory.Properties.GetValueOrDefault(0, -1) == 2, ct, 4), "lectern next page", static () => "the page did not change to 2");
            await CloseAsync();
            await sweep.CommandAsync($"setblock {at} minecraft:air", ct);
            await sweep.ExpectAsync($"item replace entity {Self} weapon.mainhand with {book}", "Replaced", ct);
            await sweep.Client.Actions.Interaction.UseItemAsync(Hand.Main, ct);
            sweep.Check(await sweep.UntilAsync(_ => sweep.SeenCount("play/open_book") > 0, ct, 4), "open book", static () => "no open_book");
            await sweep.CommandAsync($"clear {Self}", ct);
        }, ct);

        await sweep.StepAsync("jukebox", async () =>
        {
            await sweep.CommandAsync($"setblock {at} minecraft:jukebox", ct);
            await sweep.CommandAsync($"item replace entity {Self} weapon.mainhand with minecraft:music_disc_cat", ct);
            await sweep.Client.Actions.Interaction.PlaceBlockAsync(block, Direction.Up, FaceCentre, Hand.Main, false, ct);
            await Task.Delay(1_000, ct);
            if (await sweep.ReadAsync(static s => s.Inventory.HasOpenContainer, ct))
            {
                opened.Add(await sweep.ReadAsync(static s => s.Inventory.OpenContainerMenuType?.Id.Path ?? "none", ct));
                await CloseAsync();
            }

            sweep.Note($"jukebox: {await sweep.DataGetAsync($"block {at}", ct)}");
            await sweep.CommandAsync($"clear {Self}", ct);
            await sweep.CommandAsync($"setblock {at} minecraft:air", ct);
        }, ct);

        await sweep.StepAsync("sign editor", async () =>
        {
            SignEditorOpened? editor = null;
            using IDisposable subscription = sweep.Client.Events.Subscribe<SignEditorOpened>(e => editor = e);
            await sweep.CommandAsync($"setblock {at} minecraft:oak_sign[rotation=8]", ct);
            await sweep.Client.Actions.Interaction.PlaceBlockAsync(block, Direction.North, FaceCentre, Hand.Main, false, ct);
            sweep.Check(await sweep.UntilAsync(_ => editor is not null, ct, 4) && editor!.Position == block, "sign editor", () => $"{editor}");
            await sweep.Client.Actions.Interaction.UpdateSignAsync(block, ["a", "b", "", "d"], editor?.IsFrontText ?? true, ct);
            await Task.Delay(500, ct);
            NbtTag? text = await sweep.DataGetAsync($"block {at} {(editor?.IsFrontText ?? true ? "front_text" : "back_text")}.messages", ct);
            sweep.CheckEqual("[\"a\",\"b\",\"\",\"d\"]", text?.ToString(), "sign text on the server");
            await CompareBlockEntityAsync("edited sign");
            await sweep.CommandAsync($"setblock {at} minecraft:air", ct);
        }, ct);

        // Time stands still, so the server's own counters do not run on between the two reads.
        await sweep.StepAsync("freeze", () => sweep.CommandAsync("tick freeze", ct), ct);
        foreach ((string placed, string nbt) in new[]
        {
            ("oak_sign", "{front_text:{messages:[{text:\"x\",color:\"red\"},{text:\"y\",bold:true},{text:\"z\",bold:true},{text:\"w\",bold:true}],color:\"blue\",has_glowing_text:1b},is_waxed:1b}"), ("white_banner", "{CustomName:\"cn\",patterns:[{pattern:\"minecraft:creeper\",color:\"red\"}]}"),
            ("player_head", "{profile:{name:\"Head\",id:[I;1,2,3,4]},note_block_sound:\"minecraft:block.bell.use\"}"), ("decorated_pot", "{sherds:{back:{id:\"minecraft:brick\"},left:{id:\"minecraft:heart_pottery_sherd\"},right:{id:\"minecraft:brick\"},front:{id:\"minecraft:arms_up_pottery_sherd\"}}}"),
            ("campfire", "{Items:[{Slot:0b,id:\"minecraft:beef\",count:1}],CookingTotalTimes:[I;600,600,600,600]}"), ("spawner", "{SpawnData:{entity:{id:\"minecraft:pig\"}},Delay:200s}"), ("trial_spawner", "{}"), ("vault", "{}"), ("conduit", "{}"), ("end_gateway", "{Age:200L}"),
            ("structure_block", "{name:\"sweep:s\",mode:\"SAVE\",sizeX:3}"), ("jigsaw", "{name:\"sweep:j\",pool:\"minecraft:empty\"}"), ("command_block", "{Command:\"say 1\"}"), ("suspicious_sand", "{}"), ("beehive", "{}"),
            ("chiseled_bookshelf", "{}"), ("oak_shelf", "{Items:[{Slot:1b,id:\"minecraft:stone\",count:2}]}"), ("test_block", "{}"), ("test_instance_block", "{}"), ("skeleton_skull", "{custom_name:\"s\"}"), ("bell", "{}"), ("copper_golem_statue", "{}"),
        })
            await sweep.StepAsync("block entity " + placed, async () =>
            {
                await sweep.ExpectAsync($"setblock {at} minecraft:{placed}{nbt}", "Changed the block", ct);
                await CompareBlockEntityAsync(placed);

                // Level.setBlock drops the block entity with its block, on the client as well.
                await sweep.CommandAsync($"setblock {at} minecraft:air", ct);
                sweep.Check(await sweep.ReadAsync(s => s.World.GetBlockEntityNbt(block) is null, ct), "block entity without its block", () => placed);
            }, ct);

        await sweep.StepAsync("block entities in a chunk", async () =>
        {
            (string Block, BlockPos Position)[] placed = [.. new[] { "chest", "bell", "oak_sign", "beacon", "bed" }.Select((name, i) => (name == "bed" ? "red_bed" : name, new BlockPos(block.X, block.Y, block.Z + i)))];
            foreach ((string name, BlockPos position) in placed)
                await sweep.ExpectAsync(Invariant($"setblock {position.X} {position.Y} {position.Z} minecraft:{name}"), "Changed the block", ct);

            await sweep.ReconnectAsync(ct);
            foreach ((string name, BlockPos position) in placed)
                if (await sweep.DataGetAsync(Invariant($"block {position.X} {position.Y} {position.Z}"), ct) is NbtCompound server)
                    await CompareBlockEntityTypeAsync(position, server);
                else
                    sweep.Note($"{name}: the server has no block entity");

            foreach ((_, BlockPos position) in placed)
                await sweep.CommandAsync(Invariant($"setblock {position.X} {position.Y} {position.Z} minecraft:air"), ct);
        }, ct);

        await sweep.StepAsync("container closed by the server", async () =>
        {
            await sweep.CommandAsync("tick unfreeze", ct);
            await sweep.CommandAsync($"setblock {at} minecraft:chest", ct);
            await OpenAsync(block, "generic_9x3");
            await sweep.CommandAsync($"setblock {at} minecraft:air", ct);
            sweep.Check(await sweep.UntilAsync(static s => !s.Inventory.HasOpenContainer, ct, 4) && sweep.SeenCount("play/container_close") > 0, "container closed by the server", static () => "the menu is still open");
        }, ct);

        await sweep.StepAsync("merchant", async () =>
        {
            await sweep.CommandAsync(
                $"summon villager 9.5 -60 10.5 {{{SweepUuidNbt(1)},NoAI:1b,VillagerData:{{type:\"minecraft:plains\",profession:\"minecraft:librarian\",level:3}},Xp:80,Offers:{{Recipes:[{{buy:{{id:\"minecraft:emerald\",count:5}},sell:{{id:\"minecraft:book\",count:2}},maxUses:12,uses:3,xp:7,priceMultiplier:0.05f,demand:2,specialPrice:-1,rewardExp:1b}},{{buy:{{id:\"minecraft:emerald\",count:9,components:{{\"minecraft:custom_name\":\"special\"}}}},buyB:{{id:\"minecraft:book\",count:1}},sell:{{id:\"minecraft:enchanted_book\",count:1,components:{{\"minecraft:stored_enchantments\":{{\"minecraft:mending\":1}}}}}},maxUses:1,uses:1}}]}}}}", ct);
            int villager = await sweep.ReadAsync(static s => s.Entities.TryGetByUuid(SweepUuid(1), out Entity? e) ? e.Id : throw new InvalidOperationException("no villager"), ct);
            await sweep.Client.Actions.Interaction.InteractEntityAsync(villager, Hand.Main, ct);
            sweep.Check(await sweep.UntilAsync(static s => s.Inventory is { HasOpenContainer: true, Trades: not null }, ct, 5), "merchant menu", static () => "no trades");
            opened.Add(await sweep.ReadAsync(static s => s.Inventory.OpenContainerMenuType?.Id.Path ?? "none", ct));
            string trades = await sweep.ReadAsync(static s => s.Inventory.Trades is { } t
                ? $"{t.VillagerLevel} {t.Experience} {t.IsRegularVillager} " + string.Join('|', t.Offers.Select(static o => $"{Stack(o.BaseFirstCost)};{(o.SecondCost is null ? "-" : Stack(o.SecondCost))};{Stack(o.Result)};{o.Uses}/{o.MaxUses};{o.Xp};{F(o.PriceMultiplier)};{o.SpecialPrice};{o.Demand};{o.IsSoldOut}"))
                : "none", ct);
            sweep.Check(
                trades.StartsWith("3 80 True 5 minecraft:emerald;-;2 minecraft:book;3/12;7;0.05;", StringComparison.Ordinal) && trades.EndsWith(";2;False|9 minecraft:emerald{minecraft:custom_name};1 minecraft:book;1 minecraft:enchanted_book{minecraft:stored_enchantments};1/1;1;0;0;0;True", StringComparison.Ordinal),
                "trades", () => trades);
            await sweep.Client.Actions.Inventory.SelectTradeAsync(0, ct);
            await CloseAsync();
            await sweep.CommandAsync("kill @e[type=!player]", ct);
        }, ct);

        await sweep.StepAsync("mount inventory", async () =>
        {
            foreach (string type in new[] { "horse", "donkey", "llama", "nautilus" })
            {
                await sweep.CommandAsync($"summon {type} 9.5 -60 10.5 {{{SweepUuidNbt(2)},NoAI:1b,Tame:1b,ChestedHorse:1b,Strength:3,Owner:{UuidNbt(ServerContentSweep.PlayerId)}}}", ct);
                int id = await sweep.ReadAsync(static s => s.Entities.TryGetByUuid(SweepUuid(2), out Entity? e) ? e.Id : throw new InvalidOperationException("no mount"), ct);
                int before = sweep.SeenCount("play/mount_screen_open");
                await sweep.Client.Actions.Movement.SetSneakingAsync(true, ct);
                await Task.Delay(200, ct);
                await sweep.Client.Actions.Interaction.InteractEntityAsync(id, Hand.Main, ct);
                sweep.Check(await sweep.UntilAsync(_ => sweep.SeenCount("play/mount_screen_open") > before, ct, 4), "mount screen", () => type);
                sweep.Check(await sweep.UntilAsync(static s => s.Inventory.HasOpenContainer, ct, 2), "mount container", () => type);
                await CloseAsync();
                await sweep.Client.Actions.Movement.SetSneakingAsync(false, ct);
                await sweep.CommandAsync("kill @e[type=!player]", ct);
                await Task.Delay(1_200, ct);
            }
        }, ct);

        await sweep.StepAsync("recipe book", async () =>
        {
            await sweep.CommandAsync($"gamemode survival {Self}", ct);
            await sweep.CommandAsync($"recipe give {Self} *", ct);
            await sweep.CommandAsync($"setblock {at} minecraft:crafting_table", ct);
            await OpenAsync(block, "crafting");
            int recipe = await sweep.ReadAsync(static s => s.Recipes.Displays.Values.Where(static r => r.Kind is RecipeDisplayKind.CraftingShaped or RecipeDisplayKind.CraftingShapeless).Min(static r => r.DisplayId), ct);
            await sweep.Client.Actions.Inventory.PlaceRecipeAsync(recipe, false, null, ct);
            sweep.Check(await sweep.UntilAsync(_ => sweep.SeenCount("play/place_ghost_recipe") > 0, ct, 4), "ghost recipe", static () => "no place_ghost_recipe for a recipe without its ingredients");
            await CloseAsync();
            await sweep.CommandAsync($"gamemode creative {Self}", ct);
        }, ct);

        await sweep.StepAsync("cursor, cooldown, statistics, map", async () =>
        {
            await sweep.CommandAsync($"item replace entity {Self} player.cursor with minecraft:apple 3", ct);
            sweep.CheckEqual("3 minecraft:apple", await sweep.ReadAsync(static s => Stack(s.Inventory.Cursor), ct), "cursor item");

            // The server puts the stack on the cursor back into the inventory when the menu closes.
            await sweep.CommandAsync($"setblock {at} minecraft:chest", ct);
            await OpenAsync(block, "generic_9x3");
            await sweep.CommandAsync($"item replace entity {Self} player.cursor with minecraft:carrot 7", ct);
            await CloseAsync();
            sweep.Check(sweep.SeenCount("play/set_player_inventory") > 0, "returned cursor stack", static () => "no set_player_inventory");
            sweep.CheckEqual((true, true), await sweep.ReadAsync(static s => (s.Inventory.Cursor.IsEmpty, s.Inventory.PlayerSlots.Any(static i => Stack(i) == "7 minecraft:carrot")), ct), "cursor empty and stack in the inventory");
            await sweep.CommandAsync($"clear {Self}", ct);
            await sweep.Client.Actions.Inventory.SelectHeldSlotAsync(0, ct);
            await sweep.CommandAsync($"item replace entity {Self} weapon.mainhand with minecraft:ender_pearl 4", ct);
            await sweep.CommandAsync($"gamemode survival {Self}", ct);
            await sweep.Client.Actions.Interaction.UseItemAsync(Hand.Main, ct);
            sweep.Check(await sweep.UntilAsync(static s => s.Self.ItemCooldowns.Count > 0, ct, 3), "item cooldown", static () => "no cooldown for the ender pearl");
            await Task.Delay(1_500, ct);
            await sweep.CommandAsync($"gamemode creative {Self}", ct);
            await sweep.Client.Actions.Session.RequestStatisticsAsync(ct);
            sweep.Check(await sweep.UntilAsync(_ => sweep.SeenCount("play/award_stats") > 0, ct, 4), "statistics", static () => "no award_stats");
            await sweep.CommandAsync($"tp {Self} 8.5 -60 8.5", ct);
            await sweep.CommandAsync($"item replace entity {Self} weapon.mainhand with minecraft:map", ct);

            // In creative the empty map stays in the hand, and the server only draws a map that the player holds.
            await sweep.CommandAsync($"gamemode survival {Self}", ct);
            await sweep.Client.Actions.Interaction.UseItemAsync(Hand.Main, ct);
            sweep.Check(await sweep.UntilAsync(static s => s.Maps.Maps.Any(static m => m.Colors.IndexOfAnyExcept((byte)0) >= 0 && m.Icons.Count == 1), ct, 8), "filled map", static () => "no map with colors and the player icon");
            await sweep.CommandAsync($"gamemode creative {Self}", ct);
            await sweep.CommandAsync($"clear {Self}", ct);
        }, ct);

        string[] never = [.. sweep.Reports.Registry("menu").Select(static m => m.Name["minecraft:".Length..]).Except(opened)];
        sweep.Note($"menus opened={opened.Count} not opened: {string.Join(' ', never)}");
        sweep.Finish();

        async Task OpenAsync(BlockPos pos, string menu)
        {
            await sweep.Client.Actions.Interaction.PlaceBlockAsync(pos, Direction.Up, FaceCentre, Hand.Main, false, ct);
            bool open = await sweep.UntilAsync(static s => s.Inventory.HasOpenContainer, ct, 4);
            string type = await sweep.ReadAsync(static s => s.Inventory.OpenContainerMenuType?.Id.Path ?? "none", ct);
            opened.Add(type);
            sweep.Check(open && type == menu, "menu type", () => $"wanted {menu}, client {type}");
            await sweep.BarrierAsync(ct);
        }

        async Task CloseAsync()
        {
            await sweep.Client.Actions.Inventory.CloseAsync(ct);
            await sweep.BarrierAsync(ct);
            sweep.CheckEqual(false, await sweep.ReadAsync(static s => s.Inventory.HasOpenContainer, ct), "closed menu");
        }

        async Task CompareSlotsAsync(string what)
        {
            string path = what == "brewing_stand" ? "Items" : "Items";
            if (await sweep.DataGetAsync($"block {at} {path}", ct) is not NbtList items)
            {
                sweep.Problem("no server items", what);
                return;
            }

            string[] server = [.. items.Cast<NbtCompound>().Select(static i => $"{i.GetInt("Slot")}:{i.GetInt("count")} {i.GetString("id")}").Order(StringComparer.Ordinal)];
            string[] client = await sweep.ReadAsync(s => (s.Inventory.ContainerSlots ?? []).Take(s.Inventory.ActiveSlotCount - 36).Select(static (i, n) => (i, n)).Where(static i => !i.i.IsEmpty).Select(static i => $"{i.n}:{i.i.Count} {i.i.Item.Id}").Order(StringComparer.Ordinal).ToArray(), ct);

            // A furnace burns while the two reads happen, so only its ids are stable.
            sweep.Check(server.SequenceEqual(client), "container contents", () => $"{what}: server {string.Join(',', server)}, client {string.Join(',', client)}");
        }

        // The server sends a block entity's update tag, which is a part of its saved data: every key the client has must have the server's value.
        async Task CompareBlockEntityAsync(string what)
        {
            NbtCompound? client = await sweep.ReadAsync(s => s.World.GetBlockEntityNbt(block), ct);
            var server = await sweep.DataGetAsync($"block {at}", ct) as NbtCompound;
            if (client is null)
            {
                sweep.Note($"{what}: the client has no block entity");
                return;
            }

            string[] wrong = [.. client.Where(p => server is null || !server.ContainsKey(p.Key) || !server[p.Key].Equals(p.Value)).Select(p => $"{p.Key}: client {p.Value}, server {(server is not null && server.ContainsKey(p.Key) ? server[p.Key] : "nothing")}")];
            sweep.Note($"{what}: client has {string.Join(',', client.Keys)}");
            sweep.Check(wrong.Length == 0, "block entity data of " + what, () => string.Join("; ", wrong));
            await CompareBlockEntityTypeAsync(block, server);
        }

        async Task CompareBlockEntityTypeAsync(BlockPos position, NbtCompound? server)
        {
            string? type = await sweep.ReadAsync(s => s.World.GetBlockEntity(position)?.Type.Id.ToString(), ct);
            sweep.CheckEqual(server?.GetString("id"), type, "block entity type");
        }
    }

    /// <summary>Dimension changes, death and respawn, explosions, spectating, biome changes and world effects.</summary>
    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task WorldEvents(string versionName, int protocol)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        CancellationToken ct = timeout.Token;
        await using ServerContentSweep sweep = await ServerContentSweep.StartAsync(output, versionName, protocol, 7, "world", ct);

        foreach ((string dimension, string probe) in new[] { ("the_nether", "0.5 100 0.5"), ("the_end", "0.5 100 0.5"), ("overworld", "8.5 -60 8.5") })
            await sweep.StepAsync("dimension " + dimension, async () =>
            {
                await sweep.CommandAsync($"gamemode spectator {Self}", ct);
                await sweep.CommandAsync($"execute in minecraft:{dimension} run tp {Self} {probe}", ct);
                await sweep.WaitForTerrainAsync(ct);
                string client = await sweep.ReadAsync(static s => s.World.Dimension.DimensionName.ToString(), ct);
                NbtTag? server = await sweep.DataGetAsync($"entity {Self} Dimension", ct);
                sweep.Check(client.Contains(dimension, StringComparison.Ordinal) && server?.ToString().Contains(dimension, StringComparison.Ordinal) == true, "dimension", () => $"client {client}, server {server}");
                await CompareTerrainAsync(dimension, probe);
            }, ct);

        await sweep.StepAsync("biomes", async () =>
        {
            await sweep.CommandAsync($"gamemode creative {Self}", ct);
            await sweep.ExpectAsync("fillbiome 0 -64 0 15 -50 15 minecraft:cherry_grove", "iome", ct);
            sweep.Check(sweep.SeenCount("play/chunks_biomes") > 0, "biome update", static () => "no chunks_biomes");
        }, ct);

        await sweep.StepAsync("explosions", async () =>
        {
            await sweep.CommandAsync("fill -8 99 -8 24 99 24 minecraft:obsidian", ct);
            foreach ((string what, string summon, double radius, double multiplier, double yOffset) in new[]
            {
                ("tnt", "tnt {0} {{fuse:1,NoGravity:1b,Motion:[0d,0d,0d]}}", 4.0, 1.0, 0.98 * 0.0625),
                ("creeper", "creeper {0} {{NoAI:1b,NoGravity:1b,ExplosionRadius:3b,Fuse:1s,ignited:1b}}", 3.0, 1.0, 0.0),
            })
                foreach ((double dx, double dy, double dz) in new[] { (2.0, 0.5, 1.0), (-1.5, 2.0, 0.0) })
                {
                    await sweep.CommandAsync($"tp {Self} 8.5 110 8.5", ct);
                    await sweep.BarrierAsync(ct);
                    Vec3d before = await sweep.ReadAsync(static s => s.Self.Velocity, ct);
                    Vec3d position = await sweep.ReadAsync(static s => s.Self.Position, ct);
                    int explosions = sweep.SeenCount("play/explode");
                    string at = Invariant($"{8.5 + dx:0.0###} {110 + dy:0.0###} {8.5 + dz:0.0###}");
                    await sweep.CommandAsync("summon " + string.Format(CultureInfo.InvariantCulture, summon, at), ct);
                    sweep.Check(await sweep.UntilAsync(_ => sweep.SeenCount("play/explode") > explosions, ct, 5), "explode packet", () => what);
                    await sweep.BarrierAsync(ct);
                    Vec3d velocity = await sweep.ReadAsync(static s => s.Self.Velocity, ct);

                    // ServerExplosion.hurtEntities: the push runs from the centre to the eyes and shrinks with the distance of the feet over twice the radius. Nothing covers the player in the air.
                    Vec3d centre = new(8.5 + dx, 110 + dy + yOffset, 8.5 + dz);
                    double distance = Length(position.X - centre.X, position.Y - centre.Y, position.Z - centre.Z) / (radius * 2);
                    (double ex, double ey, double ez) = (position.X - centre.X, position.Y + 1.62 - centre.Y, position.Z - centre.Z);
                    double scale = (1 - distance) * multiplier / Length(ex, ey, ez);
                    Vec3d expected = new(ex * scale, ey * scale, ez * scale);
                    Vec3d gained = new(velocity.X - before.X, velocity.Y - before.Y, velocity.Z - before.Z);
                    sweep.Check(
                        Length(gained.X - expected.X, gained.Y - expected.Y, gained.Z - expected.Z) < 0.02,
                        "explosion knockback", () => $"{what} at {dx}/{dy}/{dz}: client velocity {before} -> {velocity}, vanilla adds {expected}; {sweep.Last<object>("play/explode")} {sweep.Last<object>("play/add_entity_motion")}");
                    await sweep.ReadAsync(static _ => 0, ct);
                }

            foreach (string type in new[] { "wind_charge", "breeze_wind_charge", "fireball", "end_crystal" })
            {
                await sweep.CommandAsync($"tp {Self} 8.5 101 8.5", ct);
                int explosions = sweep.SeenCount("play/explode");
                await sweep.CommandAsync(type == "end_crystal" ? "summon end_crystal 10.5 101 8.5" : $"summon {type} 8.5 102.5 11.5 {{Motion:[0d,-0.8d,0d],acceleration_power:0.1d}}", ct);
                if (type == "end_crystal")
                    await sweep.CommandAsync("damage @e[type=end_crystal,limit=1] 5 minecraft:player_attack", ct);

                sweep.Check(await sweep.UntilAsync(_ => sweep.SeenCount("play/explode") > explosions, ct, 5), "explode packet", () => type);
            }

            await sweep.CommandAsync("kill @e[type=!player]", ct);
        }, ct);

        await sweep.StepAsync("spectate", async () =>
        {
            await sweep.CommandAsync($"tp {Self} 8.5 -60 8.5", ct);
            await sweep.CommandAsync($"summon cow 9.5 -60 12.5 {{{SweepUuidNbt(5)},NoAI:1b}}", ct);
            int cow = await sweep.ReadAsync(static s => s.Entities.TryGetByUuid(SweepUuid(5), out Entity? e) ? e.Id : -1, ct);
            await sweep.CommandAsync($"gamemode spectator {Self}", ct);
            await sweep.ExpectAsync($"spectate {SweepSelector(5)} {Self}", "Now spectating", ct);
            sweep.Check(await sweep.UntilAsync(s => s.Self.CameraEntityId == cow, ct, 4), "camera", () => $"expected entity {cow}");
            await sweep.CommandAsync($"execute as {Self} run spectate", ct);
            sweep.Check(await sweep.UntilAsync(static s => s.Self.CameraEntityId is null || s.Self.CameraEntityId == s.Self.EntityId, ct, 4), "camera back", static () => "the camera is still the cow");
            await sweep.CommandAsync($"gamemode creative {Self}", ct);
            await sweep.CommandAsync("kill @e[type=!player]", ct);
        }, ct);

        await sweep.StepAsync("block and level events", async () =>
        {
            await sweep.CommandsAsync(
            [
                "fill 4 -60 14 14 -58 20 minecraft:air", "setblock 6 -60 15 minecraft:note_block", "setblock 6 -60 16 minecraft:redstone_block", "setblock 8 -60 15 minecraft:piston[facing=up]", "setblock 8 -59 15 minecraft:stone",
                "setblock 8 -60 16 minecraft:redstone_block", "setblock 10 -60 15 minecraft:dispenser[facing=up]{Items:[{Slot:0b,id:\"minecraft:arrow\",count:3}]}", "setblock 10 -60 16 minecraft:redstone_block",
                "setblock 12 -60 15 minecraft:bell", "setblock 12 -60 16 minecraft:redstone_block", "setblock 4 -55 15 minecraft:anvil", "setblock 5 -60 18 minecraft:stone", "setblock 5 -60 18 minecraft:air destroy",
            ], ct);
            await Task.Delay(1_500, ct);
            await sweep.BarrierAsync(ct);
            sweep.CheckEqual("minecraft:stone", await sweep.ReadAsync(static s => s.World.GetBlock(new BlockPos(8, -58, 15)).Block.Id.ToString(), ct), "block moved by a piston");
            await sweep.CommandAsync("place feature minecraft:oak 12 -60 24", ct);
            await sweep.CommandAsync("place structure minecraft:igloo 40 -60 40", ct);
            await sweep.CommandAsync("fill -20 -40 -20 -5 -30 -5 minecraft:glowstone", ct);
            await sweep.CommandAsync("fill -20 -40 -20 -5 -30 -5 minecraft:air", ct);
            await sweep.CommandAsync($"execute as {Self} at @s run test pos", ct);
            await sweep.CommandAsync($"give {Self} minecraft:stick 3", ct);
            await sweep.CommandAsync("kill @e[type=!player]", ct);
        }, ct);

        await sweep.StepAsync("another player", async () =>
        {
            await sweep.CommandAsync($"tp {Self} 8.5 -60 8.5", ct);
            await sweep.CommandAsync("setblock 8 -60 12 minecraft:obsidian", ct);
            UmpkClient other = await sweep.JoinAnotherPlayerAsync("UmpkOther", ct);
            await using (other)
            {
                await sweep.CommandAsync("gamemode survival UmpkOther", ct);
                await sweep.CommandAsync("tp UmpkOther 8.5 -60 10.5 0 20", ct);
                sweep.Check(await sweep.UntilAsync(static s => s.TabList.Entries.Any(static e => e.Profile.Name == "UmpkOther"), ct, 5), "second player listed", static () => "not in the tab list");

                // A goat horn sends its sound to everyone but the player who blows it.
                await sweep.CommandAsync("item replace entity UmpkOther weapon.mainhand with minecraft:goat_horn[instrument=\"minecraft:ponder_goat_horn\"]", ct);
                await other.Actions.Interaction.UseItemAsync(Hand.Main, ct);
                sweep.Check(await sweep.UntilAsync(_ => sweep.SeenCount("play/sound_entity") > 0, ct, 4), "entity sound", static () => "no sound_entity for the goat horn");
                await other.Actions.Interaction.SwingAsync(Hand.Main, ct);
                using var digging = CancellationTokenSource.CreateLinkedTokenSource(ct);
                Task dig = other.Actions.Interaction.DigBlockAsync(new BlockPos(8, -60, 12), Direction.North, digging.Token);
                sweep.Check(await sweep.UntilAsync(_ => sweep.SeenCount("play/block_destruction") > 0, ct, 30), "block destruction", static () => "no block_destruction while another player digs obsidian");
                await digging.CancelAsync();
                try
                {
                    await dig;
                }
                catch (OperationCanceledException)
                {
                }

                await other.DisconnectAsync(ct);
            }

            sweep.Check(await sweep.UntilAsync(static s => s.TabList.Entries.All(static e => e.Profile.Name != "UmpkOther"), ct, 5), "second player removed", static () => "still in the tab list");
        }, ct);

        await sweep.StepAsync("enchanted hit", async () =>
        {
            await sweep.CommandAsync($"gamemode survival {Self}", ct);
            await sweep.CommandAsync($"tp {Self} 8.5 -60 8.5 0 30", ct);
            await sweep.CommandAsync($"item replace entity {Self} weapon.mainhand with minecraft:diamond_sword[enchantments={{sharpness:5}}]", ct);
            await sweep.CommandAsync($"summon pig 8.5 -60 10.5 {{{SweepUuidNbt(7)},NoAI:1b}}", ct);
            int pig = await sweep.ReadAsync(static s => s.Entities.OfType("minecraft:pig").First().Id, ct);
            await Task.Delay(1_500, ct);
            await sweep.Client.Actions.Interaction.AttackEntityAsync(pig, ct);
            sweep.Check(await sweep.UntilAsync(_ => sweep.SeenCount("play/animate") > 0, ct, 4), "enchanted hit", static () => "no animate for a hit with an enchanted sword");
            await sweep.CommandAsync("kill @e[type=!player]", ct);
        }, ct);

        await sweep.StepAsync("totem", async () =>
        {
            await sweep.CommandAsync($"gamemode survival {Self}", ct);
            await sweep.CommandAsync($"item replace entity {Self} weapon.offhand with minecraft:totem_of_undying", ct);
            // The totem sets one point of health, and its regeneration heals in the same tick or the next one, before the server reports the health.
            bool revived = false;
            using IDisposable subscription = sweep.Client.Events.Subscribe<HealthChanged>(h => revived |= h.Health is > 0f and <= 3f);
            await sweep.CommandAsync($"damage {Self} 100 minecraft:generic", ct);
            sweep.Check(await sweep.UntilAsync(s => revived && s.Self.ActiveEffects.Count == 3, ct, 3), "totem", () => $"expected a low health and three effects, client {sweep.Client.State.Self.Health} and {string.Join(',', sweep.Client.State.Self.ActiveEffects)}");
            await sweep.CommandAsync($"effect clear {Self}", ct);
        }, ct);

        await sweep.StepAsync("damage, death and respawn", async () =>
        {
            await sweep.CommandAsync($"clear {Self}", ct);
            await sweep.CommandAsync($"effect give {Self} minecraft:instant_health 1 5", ct);
            await sweep.CommandAsync($"summon zombie 9.5 -60 9.5 {{{SweepUuidNbt(6)},NoAI:1b,PersistenceRequired:1b}}", ct);
            await Task.Delay(1_200, ct);
            await sweep.CommandAsync($"damage {Self} 3 minecraft:mob_attack by {SweepSelector(6)}", ct);
            double server = double.Parse((await sweep.DataGetAsync($"entity {Self} Health", ct))!.ToString()!.TrimEnd('f'), CultureInfo.InvariantCulture);
            sweep.Check(await sweep.UntilAsync(s => Math.Abs(s.Self.Health - server) < 0.01, ct, 2), "health", () => $"server {server}");
            sweep.Check(sweep.SeenCount("play/hurt_animation") > 0 && sweep.SeenCount("play/player_combat_enter") > 0, "hurt animation and combat", static () => "missing");
            await sweep.CommandAsync("kill @e[type=!player]", ct);
            string spawn = "12 -60 12";
            await sweep.CommandAsync($"spawnpoint {Self} {spawn}", ct);
            bool died = false;
            using IDisposable subscription = sweep.Client.Events.Subscribe<Died>(_ => died = true);
            await sweep.CommandAsync($"kill {Self}", ct);
            sweep.Check(await sweep.UntilAsync(_ => died, ct, 4) && sweep.SeenCount("play/player_combat_kill") > 0, "death", static () => "no death event");
            await Task.Delay(1_500, ct);
            RespawnOutcome outcome = await sweep.Client.Actions.Session.RespawnAsync(ct);
            sweep.Note($"respawn: {outcome}");
            sweep.Check(await sweep.UntilAsync(static s => s.Self.Health == 20f, ct, 5), "respawn", () => $"health {sweep.Client.State.Self.Health}");
            sweep.Check(await sweep.ReadAsync(static s => s.Self.LastDeathLocation is not null, ct), "last death location", static () => "none after a respawn");
            await sweep.BarrierAsync(ct);
            var pos = (NbtList)(await sweep.DataGetAsync($"entity {Self} Pos", ct))!;
            Vec3d client = await sweep.ReadAsync(static s => s.Self.Position, ct);
            sweep.Check(Math.Abs(client.X - ((NbtDouble)pos[0]).Value) < 0.01 && Math.Abs(client.Z - ((NbtDouble)pos[2]).Value) < 0.01, "respawn position", () => $"client {client}, server {pos}");
            await sweep.CommandAsync($"gamemode creative {Self}", ct);
        }, ct);

        await sweep.StepAsync("chunk unload", async () =>
        {
            int before = sweep.SeenCount("play/forget_level_chunk");
            await sweep.CommandAsync($"tp {Self} 800 100 800", ct);
            await sweep.WaitForTerrainAsync(ct);
            sweep.Check(sweep.SeenCount("play/forget_level_chunk") > before, "chunk unload", static () => "no forget_level_chunk");
            sweep.Check(await sweep.ReadAsync(static s => s.World.GetColumn(new BlockPos(0, 0, 0)) is null, ct), "old chunk dropped", static () => "the client still has chunk 0, 0");
        }, ct);
        sweep.Finish();

        static double Length(double x, double y, double z) => Math.Sqrt((x * x) + (y * y) + (z * z));

        // Generated terrain is the only source of long natural palettes. The server answers for a few columns of blocks; the client must have the same.
        async Task CompareTerrainAsync(string dimension, string probe)
        {
            string[] parts = probe.Split(' ');
            int x = (int)double.Parse(parts[0], CultureInfo.InvariantCulture), z = (int)double.Parse(parts[2], CultureInfo.InvariantCulture);
            int low = dimension == "overworld" ? -64 : 0;
            (BlockPos Pos, string Block)[] blocks = await sweep.ReadAsync(s => Enumerable.Range(0, 120).Select(i => new BlockPos(x + ((i * 7) % 31) - 15, low + i, z + ((i * 11) % 31) - 15))
                .Select(p => (p, Describe(s.World.GetBlock(p)))).ToArray(), ct);
            string log = await sweep.CommandsAsync(blocks.Select(b => $"execute in minecraft:{dimension} unless block {b.Pos.X} {b.Pos.Y} {b.Pos.Z} {b.Block} run say sweep-wrong {b.Pos.X} {b.Pos.Y} {b.Pos.Z} {b.Block}"), ct);
            string[] wrong = [.. Regex.Matches(log, "sweep-wrong [^\r\n]*").Select(static m => m.Value)];
            sweep.Note($"{dimension}: {blocks.Select(static b => b.Block).Distinct().Count()} distinct states compared");
            sweep.Check(wrong.Length == 0 && !log.Contains("Unknown", StringComparison.Ordinal) && !log.Contains("not loaded", StringComparison.Ordinal), "terrain of " + dimension, () => $"{wrong.Length}: {string.Join("; ", wrong.Take(5))} {log[..Math.Min(200, log.Length)]}");
        }

        static string Describe(Umpk.Game.Blocks.BlockState state) => state.PropertyNames.Count == 0
            ? state.Block.Id.ToString()
            : $"{state.Block.Id}[{string.Join(',', state.PropertyNames.Select(n => state.TryGetProperty(n, out string v) ? $"{n}={v}" : n))}]";
    }

    /// <summary>Servers that use the optional join content: packet compression, a resource pack the client declines, server links and a code of conduct. The first one also changes its view distance through the management interface, which no command can do.</summary>
    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task OptionalJoinContent(string versionName, int protocol)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        CancellationToken ct = timeout.Token;
        int managementPort = 25_659 + ((protocol - 777) * 10);

        // The harness turns compression off in the "key=value" line, or adds that line at the end. A properties file also takes a colon, and its last entry counts.
        string secret = Convert.ToHexString(Guid.NewGuid().ToByteArray()) + "AAAABBBB";
        await using (ServerContentSweep sweep = await ServerContentSweep.StartAsync(
            output, versionName, protocol, 8, "join", ct,
            prepare: directory => File.AppendAllText(
                Path.Combine(directory, "server.properties"),
                "\nresource-pack=http\\://localhost\\:25699/none.zip\nresource-pack-sha1=0123456789abcdef0123456789abcdef01234567\nresource-pack-prompt={\"text\":\"take it\"}\nbug-report-link=https\\://example.com/bugs\n"
                + Invariant($"management-server-enabled=true\nmanagement-server-host=127.0.0.1\nmanagement-server-port={managementPort}\nmanagement-server-secret={secret}\nmanagement-server-tls-enabled=false\nnetwork-compression-threshold=-1\nnetwork-compression-threshold: 64\n"))))
        {
            foreach (string packet in new[] { protocol >= 778 ? "login/setup_compression" : "login/login_compression", "configuration/resource_pack_push", "configuration/server_links" })
                sweep.Check(sweep.SeenCount(packet) > 0, "join packet", () => packet + " did not arrive");

            await sweep.StepAsync("view distance", async () =>
            {
                using var management = new ClientWebSocket();
                management.Options.SetRequestHeader("Authorization", "Bearer " + secret);
                await management.ConnectAsync(new Uri(Invariant($"ws://127.0.0.1:{managementPort}/")), ct);
                foreach ((string setting, int distance) in new[] { ("view_distance", 4), ("simulation_distance", 3) })
                {
                    await management.SendAsync(Encoding.UTF8.GetBytes(Invariant($"{{\"jsonrpc\":\"2.0\",\"id\":{distance},\"method\":\"minecraft:serversettings/{setting}/set\",\"params\":{{\"distance\":{distance}}}}}")), WebSocketMessageType.Text, true, ct);
                    byte[] buffer = new byte[4_096];
                    WebSocketReceiveResult answer = await management.ReceiveAsync(buffer, ct);
                    sweep.Note($"{setting}: {Encoding.UTF8.GetString(buffer, 0, answer.Count)}");
                }

                await sweep.BarrierAsync(ct);
                sweep.CheckEqual(4, sweep.Last<ClientboundSetChunkCacheRadiusPacket>("play/set_chunk_cache_radius")?.Radius, "view distance");
                sweep.CheckEqual(3, sweep.Last<ClientboundSetSimulationDistancePacket>("play/set_simulation_distance")?.SimulationDistance, "simulation distance");
            }, ct);

            await sweep.StepAsync("kick", async () =>
            {
                Disconnected? kicked = null;
                using IDisposable subscription = sweep.Client.Events.Subscribe<Disconnected>(e => kicked = e);
                await sweep.Server.SendConsoleAsync($"kick {Self} {{text:\"out\"}}", ct);
                for (int i = 0; i < 50 && kicked is null; i++)
                    await Task.Delay(100, ct);

                sweep.Check(kicked?.Info.Message?.ToPlainText().Contains("out", StringComparison.Ordinal) == true, "kick message", () => $"{kicked?.Info.Reason} {kicked?.Info.Message?.ToPlainText()}");
            }, ct);
            sweep.Finish(allowed: static problem => problem.StartsWith("[disconnect 1] in step 'kick'", StringComparison.Ordinal));
        }

        await using ServerContentSweep conduct = await ServerContentSweep.StartAsync(
            output, versionName, protocol, 8, "conduct", ct,
            prepare: static directory =>
            {
                File.AppendAllText(Path.Combine(directory, "server.properties"), "\nenable-code-of-conduct=true\n");
                string texts = Directory.CreateDirectory(Path.Combine(directory, "codeofconduct")).FullName;
                File.WriteAllText(Path.Combine(texts, "en_us.txt"), "Be kind.\nNo griefing.");
            });
        conduct.Check(conduct.SeenCount("configuration/code_of_conduct") > 0, "join packet", static () => "configuration/code_of_conduct did not arrive");
        conduct.CheckEqual("Be kind.\nNo griefing.", conduct.AcceptedConduct, "code of conduct");
        conduct.Finish();
    }
}
