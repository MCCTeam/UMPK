using System.Globalization;
using System.Text.RegularExpressions;
using Umpk.Client;
using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.IntegrationTests;

public sealed partial class ServerContentSweepLiveTests
{
    private const string Self = ServerContentSweep.Username;

    private static Guid SweepUuid(int index) => new(1, 0, 0, 0, 0, 0, 0, (byte)(index >> 24), (byte)(index >> 16), (byte)(index >> 8), (byte)index);

    private static string SweepUuidNbt(int index) => Invariant($"UUID:[I;1,0,0,{index}]");

    private static string SweepSelector(int index) => SweepUuid(index).ToString();

    /// <summary>Summons every entity type while the world is frozen, so none of them moves, burns, explodes or despawns before the comparison with the server's own entity data.</summary>
    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task EveryEntityType(string versionName, int protocol)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        CancellationToken ct = timeout.Token;
        string[] types = [];
        await using ServerContentSweep sweep = await ServerContentSweep.StartAsync(
            output, versionName, protocol, 3, "entities", ct,
            reports =>
            {
                types = [.. reports.Registry("entity_type").Select(static t => t.Name)];
                return new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["function/summon_all.mcfunction"] = string.Join('\n', types.Select((type, i) =>
                        Invariant($"summon {type} {EntityX(i)} {EntityY(i)} {EntityZ(i)} {{{SweepUuidNbt(i + 1)},Tags:[\"sweep\"],NoGravity:1b,Silent:1b,CustomNameVisible:1b,TicksFrozen:{i + 1},CustomName:{{text:\"e{i}\",color:\"red\"}}}}"))),
                };
            });

        await sweep.StepAsync("summon all", async () =>
        {
            await sweep.CommandAsync("difficulty normal", ct);
            await sweep.CommandAsync("tick freeze", ct);
            await sweep.CommandAsync($"tp {Self} 8.5 80 8.5", ct);
            await sweep.WaitForTerrainAsync(ct);
            await sweep.CommandAsync("function sweep:summon_all", ct);
            await CompareEntitiesAsync("spawn");
        }, ct);

        await sweep.StepAsync("pairing after a rejoin", async () =>
        {
            await sweep.ReconnectAsync(ct);
            await CompareEntitiesAsync("rejoin");
        }, ct);

        await sweep.StepAsync("teleport all", async () =>
        {
            await sweep.CommandAsync("execute as @e[tag=sweep] at @s run tp @s ~1.25 ~0.5 ~-2.75 77 -33", ct);
            await CompareEntitiesAsync("teleport");
        }, ct);

        await sweep.StepAsync("unfreeze and kill all", async () =>
        {
            await sweep.CommandAsync("gamemode spectator " + Self, ct);
            await sweep.CommandAsync("tick unfreeze", ct);
            for (int i = 0; i < 12; i++)
            {
                await sweep.CommandAsync("kill @e[type=!player]", ct);
                await Task.Delay(1_500, ct);
            }

            string log = await sweep.CommandAsync("execute if entity @e[type=!player]", ct);
            sweep.Check(log.Contains("Test failed", StringComparison.Ordinal), "server still has entities", () => log);
            string[] left = await sweep.ReadAsync(static s => s.Entities.All.Where(static e => e.Type.Id.Path != "player").Select(static e => $"{e.Type.Id}#{e.Id}").ToArray(), ct);
            sweep.Check(left.Length == 0, "client kept entities the server removed", () => string.Join(' ', left));
        }, ct);
        sweep.Finish();

        async Task CompareEntitiesAsync(string when)
        {
            Dictionary<int, double[]> positions = await ServerVectorsAsync(sweep, "Pos", ct);
            Dictionary<int, double[]> rotations = await ServerVectorsAsync(sweep, "Rotation", ct);
            Dictionary<int, double[]> health = await ServerVectorsAsync(sweep, "Health", ct);
            if (when == "spawn")
                sweep.Note($"entity types={types.Length} alive on the server={positions.Count} not summoned: {string.Join(' ', types.Where((_, i) => !positions.ContainsKey(i)))}");

            List<string> wrong = await sweep.ReadAsync(
                state =>
                {
                    var found = new List<string>();
                    foreach ((int i, double[] pos) in positions)
                    {
                        string type = types[i];
                        // A marker has a tracking range of zero, so no client ever hears of it.
                        if (type == "minecraft:marker")
                            continue;

                        if (!state.Entities.TryGetByUuid(SweepUuid(i + 1), out Entity? entity))
                        {
                            found.Add($"{type} missing");
                            continue;
                        }

                        if (entity.Type.Id.ToString() != type)
                            found.Add($"{type} is {entity.Type.Id}");

                        if (Math.Abs(entity.Position.X - pos[0]) > 0.001 || Math.Abs(entity.Position.Y - pos[1]) > 0.001 || Math.Abs(entity.Position.Z - pos[2]) > 0.001)
                            found.Add($"{type} at {entity.Position}, server {string.Join(' ', pos.Select(F))}");

                        if (rotations.TryGetValue(i, out double[]? rotation) && (AngleDifference(entity.Yaw, rotation[0]) > 1.5 || AngleDifference(entity.Pitch, rotation[1]) > 1.5))
                            found.Add($"{type} rotation {entity.Yaw}/{entity.Pitch}, server {string.Join('/', rotation.Select(F))}");

                        if (entity.CustomName is not { } name || Text(name) != $"e{i}(red)")
                            found.Add($"{type} name {(entity.CustomName is null ? "none" : Text(entity.CustomName))}");

                        if (!entity.Metadata.TryGet(EntityMetadataKeys.CustomNameVisible, out bool visible) || !visible)
                            found.Add($"{type} CustomNameVisible");

                        if (!entity.Metadata.TryGet(EntityMetadataKeys.Silent, out bool silent) || !silent)
                            found.Add($"{type} Silent");

                        if (!entity.Metadata.TryGet(EntityMetadataKeys.NoGravity, out bool noGravity) || !noGravity)
                            found.Add($"{type} NoGravity");

                        if (!entity.Metadata.TryGet(EntityMetadataKeys.TicksFrozen, out int frozen) || frozen != i + 1)
                            found.Add($"{type} TicksFrozen {frozen}, server {i + 1}");

                        // The server leaves the value out of the first metadata when it is the synched default of 1.
                        if (health.TryGetValue(i, out double[]? hp) && IsLiving(entity) && Math.Abs((entity.Metadata.TryGet(EntityMetadataKeys.Health, out float clientHp) ? clientHp : 1f) - hp[0]) > 0.01)
                            found.Add($"{type} health, server {F(hp[0])}");

                    }

                    return found;
                },
                ct);
            sweep.Check(wrong.Count == 0, "entity state after " + when, () => $"{wrong.Count}: {string.Join("; ", wrong)}");
        }

        static bool IsLiving(Entity entity) => entity.Type.Id.Path is not ("item" or "experience_orb" or "falling_block") && entity.Attributes.Count > 0;
        static double EntityX(int i) => ((i % 13) * 3) - 10 + 0.3;
        static double EntityZ(int i) => ((i / 13) * 3) - 10 + 0.7;
        static double EntityY(int i) => 70 + (i % 3 * 0.25);
    }

    private static double AngleDifference(double a, double b) => Math.Abs(((((a - b) % 360) + 540) % 360) - 180);

    /// <summary>Reads one numeric field of every swept entity. The server names each answer after the entity, which the sweep named after its index.</summary>
    private static async Task<Dictionary<int, double[]>> ServerVectorsAsync(ServerContentSweep sweep, string path, CancellationToken ct)
    {
        string log = await sweep.CommandAsync($"execute as @e[tag=sweep] run data get entity @s {path}", ct);
        var values = new Dictionary<int, double[]>();
        foreach (Match match in EntityDataLine().Matches(log))
            values[int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)] =
            [
                .. match.Groups[2].Value.Trim().Trim('[', ']').Split(',').Select(static v => double.Parse(v.Trim().TrimEnd('d', 'f', 's', 'b'), CultureInfo.InvariantCulture)),
            ];

        return values;
    }

    [GeneratedRegex(@"\be(\d+) has the following entity data: (\[[^\]]*\]|\S+)")]
    private static partial Regex EntityDataLine();

    /// <summary>Entities whose data uses the less common metadata types: variants, items, block states, display fields, profiles, poses.</summary>
    private static IEnumerable<(string Type, string Nbt, string Key)> EntityVariants(int protocol)
    {
        yield return ("minecraft:text_display", "text:{text:\"hi\",bold:true},line_width:50,background:1073741824,text_opacity:100b,shadow:1b,see_through:1b,default_background:0b,alignment:\"left\",billboard:\"center\",brightness:{sky:3,block:7},view_range:2f,shadow_radius:1f,shadow_strength:2f,width:3f,height:4f,glow_color_override:255,start_interpolation:5,interpolation_duration:10,teleport_duration:7,transformation:{translation:[1f,2f,3f],scale:[1f,2f,0.5f],left_rotation:[0f,0.7071f,0f,0.7071f],right_rotation:{angle:1f,axis:[0f,1f,0f]}}", "text_display");
        yield return ("minecraft:item_display", "item:{id:\"minecraft:diamond_sword\",count:1,components:{\"minecraft:enchantments\":{\"minecraft:sharpness\":3}}},item_display:\"head\"", "item_display");
        yield return ("minecraft:block_display", "block_state:{id:\"minecraft:oak_stairs\",properties:{facing:\"east\",half:\"top\"}}", "block_display");
        yield return ("minecraft:interaction", "width:2f,height:3f,response:1b", "interaction");
        yield return ("minecraft:item", "Item:{id:\"minecraft:golden_apple\",count:3},PickupDelay:32767", "item");
        yield return ("minecraft:item_frame", "Item:{id:\"minecraft:clock\",count:1},ItemRotation:3b,Facing:3b,Fixed:1b", "item_frame");
        yield return ("minecraft:glow_item_frame", "Item:{id:\"minecraft:map\",count:1},Facing:1b,Fixed:1b", "glow_item_frame");
        yield return ("minecraft:painting", "variant:\"minecraft:kebab\",facing:2b", "painting");
        yield return ("minecraft:falling_block", "BlockState:{id:\"minecraft:anvil\",properties:{facing:\"east\"}},Time:1", "falling_block");
        yield return ("minecraft:armor_stand", "ShowArms:1b,Small:1b,NoBasePlate:1b,Pose:{Head:[10f,20f,30f],Body:[1f,2f,3f],LeftArm:[4f,5f,6f],RightArm:[7f,8f,9f],LeftLeg:[11f,12f,13f],RightLeg:[14f,15f,16f]}", "armor_stand");
        yield return ("minecraft:villager", "VillagerData:{type:\"minecraft:jungle\",profession:\"minecraft:librarian\",level:4}", "villager");
        yield return ("minecraft:zombie_villager", "VillagerData:{type:\"minecraft:snow\",profession:\"minecraft:armorer\",level:2},ConversionTime:900", "zombie_villager");
        yield return ("minecraft:cat", "variant:\"minecraft:jellie\",CollarColor:4b,sound_variant:\"minecraft:royal\"", "cat");
        yield return ("minecraft:wolf", "variant:\"minecraft:rusty\",CollarColor:6b,sound_variant:\"minecraft:cute\",AngerTime:400", "wolf");
        yield return ("minecraft:frog", "variant:\"minecraft:warm\"", "frog");
        yield return ("minecraft:pig", "variant:\"minecraft:cold\"", "pig");
        yield return ("minecraft:cow", "variant:\"minecraft:warm\"", "cow");
        yield return ("minecraft:chicken", "variant:\"minecraft:cold\"", "chicken");
        yield return ("minecraft:fox", "Type:\"snow\",Sleeping:1b,Trusted:[[I;1,2,3,4],[I;5,6,7,8]]", "fox");
        yield return ("minecraft:mooshroom", "Type:\"brown\"", "mooshroom");
        yield return ("minecraft:parrot", "Variant:3", "parrot");
        yield return ("minecraft:rabbit", "RabbitType:5", "rabbit");
        yield return ("minecraft:axolotl", "Variant:4", "axolotl");
        yield return ("minecraft:tropical_fish", "Variant:67699456", "tropical_fish");
        yield return ("minecraft:salmon", "type:\"large\"", "salmon");
        yield return ("minecraft:horse", "Variant:772,Tame:1b,equipment:{body:{id:\"minecraft:diamond_horse_armor\"},saddle:{id:\"minecraft:saddle\"}}", "horse");
        yield return ("minecraft:llama", "Variant:2,Strength:4,equipment:{body:{id:\"minecraft:red_carpet\"}}", "llama");
        yield return ("minecraft:sheep", "Color:9b,Sheared:1b", "sheep");
        yield return ("minecraft:shulker", "Color:3b,Peek:60b,AttachFace:0b", "shulker");
        yield return ("minecraft:panda", "MainGene:\"playful\",HiddenGene:\"weak\"", "panda");
        yield return ("minecraft:goat", "IsScreamingGoat:1b,HasLeftHorn:0b", "goat");
        yield return ("minecraft:bee", "HasNectar:1b,HasStung:1b", "bee");
        yield return ("minecraft:creeper", "powered:1b,ignited:0b", "creeper");
        yield return ("minecraft:enderman", "carriedBlockState:{id:\"minecraft:grass_block\",properties:{snowy:\"false\"}}", "enderman");
        yield return ("minecraft:slime", "Size:5", "slime");
        yield return ("minecraft:phantom", "size:4", "phantom");
        yield return ("minecraft:sniffer", "", "sniffer");
        yield return ("minecraft:armadillo", "state:\"scared\"", "armadillo");
        yield return ("minecraft:allay", "equipment:{mainhand:{id:\"minecraft:cookie\",count:1}}", "allay");
        yield return ("minecraft:firework_rocket", "LifeTime:600,ShotAtAngle:1b,FireworksItem:{id:\"minecraft:firework_rocket\",count:1,components:{\"minecraft:fireworks\":{flight_duration:2}}}", "firework_rocket");
        yield return ("minecraft:arrow", "crit:1b,item:{id:\"minecraft:tipped_arrow\",count:1,components:{\"minecraft:potion_contents\":{potion:\"minecraft:swiftness\"}}}", "arrow");
        yield return ("minecraft:trident", "item:{id:\"minecraft:trident\",count:1,components:{\"minecraft:enchantments\":{\"minecraft:loyalty\":3}}}", "trident");
        yield return ("minecraft:splash_potion", "Item:{id:\"minecraft:splash_potion\",count:1,components:{\"minecraft:potion_contents\":{potion:\"minecraft:harming\"}}}", "splash_potion");
        yield return ("minecraft:area_effect_cloud", "Radius:4f,Duration:5000,custom_particle:{type:\"minecraft:dust\",color:[1f,0f,0f],scale:2f},potion_contents:{custom_color:255}", "area_effect_cloud");
        yield return ("minecraft:chest_minecart", "DisplayState:\"minecraft:stone\",DisplayOffset:9", "chest_minecart");
        yield return ("minecraft:command_block_minecart", "Command:\"say x\",LastOutput:{text:\"last\"}", "command_block_minecart");
        yield return ("minecraft:tnt", "fuse:3000,block_state:{id:\"minecraft:oak_log\",properties:{axis:\"x\"}}", "tnt");
        yield return ("minecraft:end_crystal", "beam_target:[I;1,2,3],ShowBottom:0b", "end_crystal");
        yield return ("minecraft:mannequin", "profile:{name:\"Mann\",model:\"slim\",texture:\"minecraft:entity/player/slim/alex\"},hidden_layers:[\"cape\",\"hat\"],main_hand:\"left\",description:{text:\"D\",color:\"blue\"},pose:\"crouching\",immovable:1b", "mannequin");
        yield return ("minecraft:warden", "anger:{suspects:[]}", "warden");
        yield return ("minecraft:iron_golem", "PlayerCreated:1b,Health:20f", "iron_golem");
        yield return ("minecraft:copper_golem", "weather_state:\"oxidized\"", "copper_golem");
        yield return ("minecraft:snow_golem", "Pumpkin:0b", "snow_golem");
        yield return ("minecraft:vex", "life_ticks:900", "vex");
        yield return ("minecraft:ominous_item_spawner", "item:{id:\"minecraft:potion\",count:1},spawn_item_after_ticks:5000L", "ominous_item_spawner");
        yield return ("minecraft:eye_of_ender", "Item:{id:\"minecraft:ender_eye\",count:1}", "eye_of_ender");
        if (protocol >= 778)
        {
            yield return ("minecraft:frostbite", "", "frostbite");
            yield return ("minecraft:ice_ball", "", "ice_ball");
        }
    }

    /// <summary>Entities with data, then the events an entity goes through: motion, riding, leashes, equipment, attributes, damage, death, projectiles and pickup.</summary>
    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task EntityLife(string versionName, int protocol)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        CancellationToken ct = timeout.Token;
        await using ServerContentSweep sweep = await ServerContentSweep.StartAsync(output, versionName, protocol, 4, "entity-life", ct);
        IReadOnlyDictionary<string, int> blockIds = sweep.Reports.BlockStates.ToDictionary(static b => b.ToString(), static b => b.Id, StringComparer.Ordinal);
        int next = 0;

        await sweep.StepAsync("setup", async () =>
        {
            await sweep.CommandAsync("difficulty normal", ct);
            await sweep.CommandAsync($"tp {Self} 8.5 -60 8.5 0 0", ct);
            await sweep.WaitForTerrainAsync(ct);
            await sweep.CommandAsync("tick freeze", ct);
        }, ct);

        foreach ((string type, string nbt, string key) in EntityVariants(protocol))
            await sweep.StepAsync("variant " + key, async () =>
            {
                int id = await SummonAsync(type, "8.5 -58 11.5", nbt);
                Entity? entity = await EntityAsync(id);
                sweep.Check(entity?.Type.Id.ToString() == type, "variant entity", () => $"{type}: client has {entity?.Type.Id.ToString() ?? "nothing"}");
                if (entity is not null)
                {
                    string values = await sweep.ReadAsync(_ => string.Join(' ', entity.Metadata.Entries.Where(static e => e.Key > 7).OrderBy(static e => e.Key).Select(static e => $"{e.Key}={e.Value.Kind}:{Describe(e.Value)}")), ct);
                    sweep.Note($"{key}: {values}");
                    CheckVariant(key, values, entity);
                }

                await sweep.CommandAsync("kill " + SweepSelector(id), ct);
            }, ct);

        await sweep.StepAsync("unfreeze", async () =>
        {
            await sweep.CommandAsync("tick unfreeze", ct);
            await sweep.CommandAsync("kill @e[type=!player]", ct);
            await sweep.CommandAsync($"gamemode creative {Self}", ct);
        }, ct);

        await sweep.StepAsync("movement", async () =>
        {
            foreach (string type in new[] { "minecraft:pig", "minecraft:armor_stand", "minecraft:oak_boat", "minecraft:item_display", "minecraft:arrow", "minecraft:bat", "minecraft:minecart" })
            {
                int id = await SummonAsync(type, "4.5 -50 12.5", "NoAI:1b,NoGravity:1b");
                foreach (string move in new[] { "~0.5 ~ ~", "~0.01 ~0.02 ~-0.03", "~7.9 ~ ~", "~-20 ~3 ~1", "~ ~ ~ 90 20", "~1 ~1 ~1 -135 -60" })
                {
                    await sweep.CommandAsync($"execute as {SweepSelector(id)} at @s run tp @s {move}", ct);
                    await Task.Delay(200, ct);
                    await sweep.BarrierAsync(ct);
                    await ComparePositionAsync(id, type + " moved by " + move, type == "minecraft:armor_stand");
                }

                await sweep.CommandAsync("kill " + SweepSelector(id), ct);
            }
        }, ct);

        await sweep.StepAsync("walking mobs", async () =>
        {
            // The mobs walk for a few seconds on their own, then the server stops them: the client must end where the server says.
            var ids = new List<(int Id, string Type)>();
            foreach (string type in new[] { "minecraft:cow", "minecraft:chicken", "minecraft:rabbit", "minecraft:slime", "minecraft:bee", "minecraft:parrot" })
                ids.Add((await SummonAsync(type, "10.5 -60 14.5", string.Empty), type));

            await Task.Delay(8_000, ct);
            await sweep.CommandAsync("tick freeze", ct);
            await Task.Delay(300, ct);
            await sweep.BarrierAsync(ct);
            foreach ((int id, string type) in ids)
                await ComparePositionAsync(id, type + " walked", checkRotation: false);

            await sweep.CommandAsync("tick unfreeze", ct);
            await sweep.CommandAsync("kill @e[type=!player]", ct);
        }, ct);

        await sweep.StepAsync("velocity", async () =>
        {
            int id = await SummonAsync("minecraft:arrow", "4.5 -40 12.5", "NoGravity:1b,Motion:[0.25d,0.5d,-0.125d]");
            Entity arrow = await RequireAsync(id, "arrow");
            Vec3d velocity = await sweep.ReadAsync(_ => arrow.Velocity, ct);
            sweep.Check(velocity.X > 0.1 && velocity.Y > 0.2 && velocity.Z < -0.05, "spawn velocity", () => $"client {velocity}");
            int fireball = await SummonAsync("minecraft:fireball", "4.5 -40 16.5", "acceleration_power:0.05d,Motion:[0.0d,0.1d,0.0d]");
            await RequireAsync(fireball, "fireball");
            await sweep.CommandAsync($"data modify entity {SweepSelector(fireball)} acceleration_power set value 0.2d", ct);
            await Task.Delay(700, ct);
            await sweep.CommandAsync("kill @e[type=!player]", ct);
        }, ct);

        await sweep.StepAsync("riding", async () =>
        {
            int horse = await SummonAsync("minecraft:horse", "8.5 -60 11.5", "NoAI:1b,Tame:1b,equipment:{saddle:{id:\"minecraft:saddle\"}}");
            int pig = await SummonAsync("minecraft:pig", "9.5 -60 11.5", "NoAI:1b");
            await sweep.ExpectAsync($"ride {SweepSelector(pig)} mount {SweepSelector(horse)}", "started riding", ct);
            Entity pigEntity = await RequireAsync(pig, "pig");
            Entity horseEntity = await RequireAsync(horse, "horse");
            await sweep.ReadAsync(_ =>
            {
                sweep.Check(ReferenceEquals(pigEntity.Vehicle, horseEntity) && horseEntity.Passengers.Contains(pigEntity), "mount", () => $"pig vehicle {pigEntity.Vehicle?.Id}, horse passengers {horseEntity.Passengers.Count}");
                return 0;
            }, ct);
            await sweep.ExpectAsync($"ride {SweepSelector(pig)} dismount", "stopped riding", ct);
            await sweep.ReadAsync(_ =>
            {
                sweep.Check(pigEntity.Vehicle is null && horseEntity.Passengers.Count == 0, "dismount", () => $"pig vehicle {pigEntity.Vehicle?.Id}");
                return 0;
            }, ct);

            await sweep.ExpectAsync($"ride {Self} mount {SweepSelector(horse)}", "started riding", ct);
            bool riding = await sweep.ReadAsync(s => horseEntity.Passengers.Any(p => p.Uuid == ServerContentSweep.PlayerId) || (s.Entities.Get(s.Self.EntityId)?.Vehicle is { } v && v.Id == horse), ct);
            sweep.Check(riding, "player mount", static () => "the client does not list the player as the horse's passenger");
            await sweep.CommandAsync($"effect give {SweepSelector(horse)} minecraft:speed 30 2", ct);
            bool effect = await sweep.UntilAsync(_ => horseEntity.Effects.Values.Any(static e => e.Effect.Id.Path == "speed" && e.Amplifier == 2), ct, 3);
            sweep.Check(effect, "effect of the ridden vehicle", () => $"horse effects: {horseEntity.Effects.Count}");
            await sweep.CommandAsync($"effect clear {SweepSelector(horse)}", ct);
            sweep.Check(await sweep.UntilAsync(_ => horseEntity.Effects.Count == 0, ct, 3), "effect removal of the ridden vehicle", static () => "still listed");
            await sweep.ExpectAsync($"ride {Self} dismount", "stopped riding", ct);
            await sweep.CommandAsync("kill @e[type=!player]", ct);
        }, ct);

        await sweep.StepAsync("leash", async () =>
        {
            int pig = await SummonAsync("minecraft:pig", "9.5 -60 11.5", $"leash:{{UUID:{UuidNbt(ServerContentSweep.PlayerId)}}}");
            Entity entity = await RequireAsync(pig, "leashed pig");
            sweep.Check(await sweep.UntilAsync(s => entity.LeashHolder is { } holder && holder.Id == s.Self.EntityId, ct, 4), "leash to the player", () => $"holder {entity.LeashHolder?.Id.ToString(CultureInfo.InvariantCulture) ?? "none"}");
            int boat = await SummonAsync("minecraft:oak_boat", "10.5 -60 11.5", $"leash:{{UUID:[I;1,0,0,{pig}]}}");
            Entity boatEntity = await RequireAsync(boat, "leashed boat");
            sweep.Check(await sweep.UntilAsync(_ => ReferenceEquals(boatEntity.LeashHolder, entity), ct, 4), "leash between entities", () => $"holder {boatEntity.LeashHolder?.Id.ToString(CultureInfo.InvariantCulture) ?? "none"}");
            await sweep.CommandAsync($"execute as {SweepSelector(pig)} at @s run tp @s ~60 ~ ~", ct);
            sweep.Check(await sweep.UntilAsync(_ => entity.LeashHolder is null, ct, 4), "leash break", static () => "the client still has the holder");
            await sweep.CommandAsync("kill @e[type=!player]", ct);
        }, ct);

        await sweep.StepAsync("equipment", async () =>
        {
            int zombie = await SummonAsync("minecraft:zombie", "9.5 -60 11.5", "NoAI:1b,PersistenceRequired:1b");
            Entity entity = await RequireAsync(zombie, "zombie");
            (string Slot, EquipmentSlot Client, string Item)[] slots =
            [
                ("weapon.mainhand", EquipmentSlot.MainHand, "minecraft:iron_sword"), ("weapon.offhand", EquipmentSlot.OffHand, "minecraft:shield"), ("armor.feet", EquipmentSlot.Feet, "minecraft:iron_boots"),
                ("armor.legs", EquipmentSlot.Legs, "minecraft:iron_leggings"), ("armor.chest", EquipmentSlot.Chest, "minecraft:elytra"), ("armor.head", EquipmentSlot.Head, "minecraft:carved_pumpkin"),
            ];
            foreach ((string slot, EquipmentSlot client, string item) in slots)
            {
                await sweep.ExpectAsync($"item replace entity {SweepSelector(zombie)} {slot} with {item}[custom_name=\"q\"]", "Replaced", ct);
                string shown = string.Empty;
                sweep.Check(await sweep.UntilAsync(_ => (shown = EquipmentText(entity, client)) == $"1 {item}{{minecraft:custom_name}}", ct, 3), "equipment", () => $"{slot}: {shown}");
            }

            await sweep.CommandAsync($"item replace entity {SweepSelector(zombie)} armor.head with minecraft:air", ct);
            sweep.Check(await sweep.UntilAsync(_ => EquipmentText(entity, EquipmentSlot.Head) == "empty", ct, 3), "equipment removal", () => EquipmentText(entity, EquipmentSlot.Head));
            await sweep.CommandAsync("kill @e[type=!player]", ct);
        }, ct);

        await sweep.StepAsync("attributes", async () =>
        {
            int horse = await SummonAsync("minecraft:horse", "9.5 -60 11.5", "NoAI:1b");
            Entity entity = await RequireAsync(horse, "horse");
            foreach ((string attribute, int attributeId) in sweep.Reports.Registry("attribute"))
                foreach ((string target, Func<ClientState, AttributeMap> map) in new (string, Func<ClientState, AttributeMap>)[] { (SweepSelector(horse), _ => entity.Attributes), (Self, static s => s.Self.Attributes.Map) })
                {
                    int updates = sweep.SeenCount("play/update_attributes");
                    string log = await sweep.CommandAsync($"attribute {target} {attribute} modifier add sweep:m 0.5 add_multiplied_total", ct);
                    if (!log.Contains("Added modifier", StringComparison.Ordinal))
                        continue;

                    string answer = await sweep.CommandAsync($"attribute {target} {attribute} get", ct);
                    Match server = Regex.Match(answer, @"is (-?[\d.]+(?:E-?\d+)?)");
                    AttributeInstance? instance = await sweep.ReadAsync(s => map(s).TryGet(Identifier.Parse(attribute), out AttributeInstance found) ? found : null, ct);

                    // The server keeps some attributes to itself.
                    bool sent = sweep.SeenCount("play/update_attributes") > updates
                        && sweep.Last<ClientboundUpdateAttributesPacket>("play/update_attributes")!.Attributes.Any(a => a.ModernId == attributeId);
                    if (instance is null && sent)
                        sweep.Problem("attribute missing", $"{attribute} of {target}");

                    if (instance is null || !sent)
                    {
                        sweep.Note($"attribute {attribute} of {(target == Self ? "the player" : "the horse")} is not synchronized to the client");
                    }
                    else
                    {
                        double value = await sweep.ReadAsync(_ => instance.Value, ct);
                        sweep.Check(server.Success && Math.Abs(value - double.Parse(server.Groups[1].Value, CultureInfo.InvariantCulture)) < 1e-4 * Math.Max(1, Math.Abs(value)), "attribute value", () => $"{attribute} of {target}: client {F(value)}, server says {answer.Trim()}");
                        bool has = await sweep.ReadAsync(_ => instance.TryGetModifier(Identifier.Parse("sweep:m"), out AttributeModifier m) && m.Amount == 0.5 && m.Operation == AttributeModifierOperation.AddMultipliedTotal, ct);
                        sweep.Check(has, "attribute modifier", () => $"{attribute} of {target}");
                    }

                    await sweep.CommandAsync($"attribute {target} {attribute} modifier remove sweep:m", ct);
                }

            await sweep.CommandAsync("kill @e[type=!player]", ct);
        }, ct);

        await sweep.StepAsync("damage and death", async () =>
        {
            int cow = await SummonAsync("minecraft:cow", "9.5 -60 11.5", "NoAI:1b");
            Entity entity = await RequireAsync(cow, "cow");
            int damageEvents = sweep.SeenCount("play/damage_event");
            string[] damageTypes = [.. sweep.Reports.DataPackEntries("damage_type")];
            sweep.Note($"damage types={damageTypes.Length}");
            foreach (string type in damageTypes)
            {
                await sweep.CommandAsync($"data merge entity {SweepSelector(cow)} {{Health:10f,HurtTime:0s}}", ct);
                await sweep.CommandAsync($"damage {SweepSelector(cow)} 1 {type} by {Self}", ct);
                await Task.Delay(600, ct);
            }

            sweep.Check(sweep.SeenCount("play/damage_event") - damageEvents >= damageTypes.Length * 9 / 10, "damage events", () => $"{sweep.SeenCount("play/damage_event") - damageEvents} for {damageTypes.Length} damage types");
            double hp = (await ServerNumberAsync($"entity {SweepSelector(cow)} Health"))!.Value;
            float client = await sweep.ReadAsync(_ => entity.Metadata.TryGet(EntityMetadataKeys.Health, out float h) ? h : float.NaN, ct);
            sweep.Check(Math.Abs(client - hp) < 0.01, "health after damage", () => $"client {client}, server {hp}");
            await sweep.CommandAsync($"damage {SweepSelector(cow)} 1000", ct);
            sweep.Check(await sweep.UntilAsync(s => s.Entities.Get(entity.Id) is null, ct, 5), "dead entity removed", static () => "the cow is still tracked");
        }, ct);

        await sweep.StepAsync("pickup", async () =>
        {
            await sweep.CommandAsync($"clear {Self}", ct);
            await sweep.CommandAsync($"gamemode survival {Self}", ct);
            int before = sweep.SeenCount("play/take_item_entity");
            await sweep.CommandAsync($"execute at {Self} run summon item ~ ~ ~ {{Item:{{id:\"minecraft:emerald\",count:7}}}}", ct);
            sweep.Check(await sweep.UntilAsync(static s => s.Inventory.PlayerSlots.Any(static i => i.Item.Id.Path == "emerald" && i.Count == 7), ct, 5), "picked up item", static () => "no emeralds in the client inventory");
            sweep.Check(sweep.SeenCount("play/take_item_entity") > before, "take_item_entity", static () => "not received");
            await sweep.CommandAsync($"execute at {Self} run summon experience_orb ~ ~ ~ {{Value:40}}", ct);
            sweep.Check(await sweep.UntilAsync(static s => s.Self.TotalExperience >= 40, ct, 5), "picked up experience", static () => "total experience below 40");
            await sweep.CommandAsync($"execute at {Self} run summon arrow ~ ~0.1 ~ {{inGround:1b,pickup:1b,item:{{id:\"minecraft:spectral_arrow\",count:1}}}}", ct);
            await Task.Delay(1_500, ct);
            await sweep.CommandAsync($"gamemode creative {Self}", ct);
        }, ct);

        await sweep.StepAsync("animations and special entities", async () =>
        {
            int zombie = await SummonAsync("minecraft:zombie", "9.5 -60 11.5", "NoAI:1b");
            await sweep.CommandAsync($"swing {SweepSelector(zombie)}", ct);
            await sweep.CommandAsync($"swing {SweepSelector(zombie)} offhand minecraft:stab 9", ct);
            await sweep.CommandAsync($"swing {Self} mainhand", ct);
            await SummonAsync("minecraft:lightning_bolt", "20.5 -60 20.5", string.Empty);
            await SummonAsync("minecraft:evoker_fangs", "12.5 -60 12.5", string.Empty);
            await SummonAsync("minecraft:falling_block", "14.5 -55 12.5", "BlockState:\"minecraft:sand\",Time:1");
            await SummonAsync("minecraft:firework_rocket", "12.5 -50 12.5", "LifeTime:5,FireworksItem:{id:\"minecraft:firework_rocket\",count:1,components:{\"minecraft:fireworks\":{explosions:[{shape:\"star\",colors:[I;255]}]}}}");
            foreach (string projectile in new[] { "snowball", "egg", "ender_pearl", "experience_bottle", "small_fireball", "dragon_fireball", "wither_skull", "shulker_bullet", "llama_spit", "wind_charge", "breeze_wind_charge", "splash_potion", "lingering_potion", "trident", "spectral_arrow" })
                await SummonAsync(Minecraft(projectile), "16.5 -50 16.5", "Motion:[0.1d,-0.5d,0.05d]");

            if (protocol >= 778)
                await SummonAsync("minecraft:ice_ball", "16.5 -50 18.5", "Motion:[0.1d,-0.5d,0.05d]");

            await Task.Delay(4_000, ct);
            await sweep.BarrierAsync(ct);
            await sweep.CommandAsync("fill 20 -60 0 30 -60 0 minecraft:rail", ct);
            await SummonAsync("minecraft:minecart", "20.5 -60 0.5", "Motion:[1.0d,0.0d,0.0d]");
            await Task.Delay(1_500, ct);
            await sweep.CommandAsync("kill @e[type=!player]", ct);
        }, ct);

        sweep.Finish();

        async Task<int> SummonAsync(string type, string position, string nbt)
        {
            int id = ++next;
            await sweep.ExpectAsync($"summon {type} {position} {{{SweepUuidNbt(id)}{(nbt.Length == 0 ? string.Empty : "," + nbt)}}}", "Summoned new", ct);
            return id;
        }

        Task<Entity?> EntityAsync(int id) => sweep.ReadAsync(s => s.Entities.TryGetByUuid(SweepUuid(id), out Entity? entity) ? entity : null, ct);

        async Task<Entity> RequireAsync(int id, string what) => await EntityAsync(id) ?? throw new InvalidOperationException($"The client does not track the {what}.");

        async Task<double?> ServerNumberAsync(string target) =>
            await sweep.DataGetAsync(target, ct) is { } tag ? double.Parse(tag.ToString()!.TrimEnd('f', 'd', 's', 'b', 'L'), CultureInfo.InvariantCulture) : null;

        async Task ComparePositionAsync(int id, string what, bool checkRotation)
        {
            Entity entity = await RequireAsync(id, what);
            if (await sweep.DataGetAsync($"entity {SweepSelector(id)} Pos", ct) is not NbtList pos || await sweep.DataGetAsync($"entity {SweepSelector(id)} Rotation", ct) is not NbtList rotation)
            {
                sweep.Problem("server has no position", what);
                return;
            }

            (Vec3d client, float yaw, float pitch) = await sweep.ReadAsync(_ => (entity.Position, entity.Yaw, entity.Pitch), ct);
            double[] server = [.. pos.Select(static p => ((NbtDouble)p).Value)];
            double error = Math.Max(Math.Abs(client.X - server[0]), Math.Max(Math.Abs(client.Y - server[1]), Math.Abs(client.Z - server[2])));

            // ServerEntity sends a move only when it is at least 2^-18 squared blocks long or every 60 ticks, and encodes it in 1/4096 blocks.
            sweep.Check(error < 0.01, "entity position", () => $"{what}: client {client}, server {string.Join(' ', server.Select(F))}");
            if (checkRotation)
                sweep.Check(AngleDifference(yaw, ((NbtFloat)rotation[0]).Value) < 1.5 && AngleDifference(pitch, ((NbtFloat)rotation[1]).Value) < 1.5, "entity rotation", () => $"{what}: client {yaw}/{pitch}, server {rotation}");

        }

        void CheckVariant(string key, string values, Entity entity)
        {
            string[] expected = key switch
            {
                "text_display" => ["hi(bold)", "Quaternion"],
                "item_display" => ["minecraft:diamond_sword{minecraft:enchantments}"],
                "block_display" => [Invariant($":{blockIds["minecraft:oak_stairs[facing=east,half=top,shape=straight,waterlogged=false]"]}")],
                "item" => ["3 minecraft:golden_apple"],
                "item_frame" => ["1 minecraft:clock"],
                "armor_stand" => ["X = 10, Y = 20, Z = 30"],
                "enderman" => [Invariant($":{blockIds["minecraft:grass_block[snowy=false]"]}")],
                "tnt" => [Invariant($":{blockIds["minecraft:oak_log[axis=x]"]}")],
                "firework_rocket" => ["1 minecraft:firework_rocket{minecraft:fireworks}"],
                "splash_potion" => ["1 minecraft:splash_potion{minecraft:potion_contents}"],
                "fox" => ["00000001-0000-0002-0000-000300000004", "00000005-0000-0006-0000-000700000008"],
                "mannequin" => ["Mann", "D(blue)"],
                "command_block_minecart" => ["say x", "last"],
                "slime" => [":6"],
                "ominous_item_spawner" => ["1 minecraft:potion"],
                _ => [],
            };
            foreach (string part in expected)
                sweep.Check(values.Contains(part, StringComparison.Ordinal), "metadata of " + key, () => $"no '{part}' in {values}");

            if (key == "villager")
                sweep.CheckEqual((1, 9, 4), (entity.VillagerData?.Type ?? -1, entity.VillagerData?.Profession ?? -1, entity.VillagerData?.Level ?? -1), "villager data");

        }

        static string Describe(MetadataValue value) => value.Kind switch
        {
            MetadataValueKind.Byte => $"{value.AsByte()}",
            MetadataValueKind.VarInt => $"{value.AsVarInt()}",
            MetadataValueKind.VarLong => $"{value.AsVarLong()}",
            MetadataValueKind.Float => F(value.AsFloat()),
            MetadataValueKind.Boolean => $"{value.AsBoolean()}",
            MetadataValueKind.Direction => $"{value.AsDirection()}",
            MetadataValueKind.BlockState => $"{value.AsBlockState()}",
            MetadataValueKind.OptionalBlockState => $"{value.AsOptionalBlockState()}",
            MetadataValueKind.OptionalVarInt => $"{value.AsOptionalVarInt()}",
            MetadataValueKind.OptionalUuid => $"{value.AsOptionalUuid()}",
            MetadataValueKind.OptionalPosition => $"{value.AsOptionalPosition()}",
            MetadataValueKind.Position => $"{value.AsPosition()}",
            MetadataValueKind.String => value.AsString(),
            MetadataValueKind.Component => Text(value.AsComponent()),
            MetadataValueKind.OptionalComponent => value.AsOptionalComponent() is { } text ? Text(text) : "none",
            MetadataValueKind.Rotations => $"{value.AsRotations()}",
            MetadataValueKind.Vector3 => $"{value.AsVector3()}",
            MetadataValueKind.Quaternion => $"{value.AsQuaternion()}",
            MetadataValueKind.VillagerData => $"{value.AsVillagerData()}",
            MetadataValueKind.ResolvableProfile => $"{value.AsResolvableProfile()}",
            MetadataValueKind.Pose => $"{value.AsPose()}",
            MetadataValueKind.Particle => $"{value.AsParticle()}",
            MetadataValueKind.Particles => string.Join('+', value.AsParticles()),
            MetadataValueKind.Slot => value.AsSlot() is ItemStack stack ? Stack(stack) : value.AsSlot()?.ToString() ?? "empty",
            _ => value.Kind.ToString(),
        };

        static string EquipmentText(Entity entity, EquipmentSlot slot) => entity.TryGetEquipment(slot, out IMetadataSlot? item) && item is ItemStack stack ? Stack(stack) : "empty";
    }

    private static string UuidNbt(Guid id)
    {
        byte[] bytes = id.ToByteArray(bigEndian: true);
        return Invariant($"[I;{string.Join(',', Enumerable.Range(0, 4).Select(i => System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(i * 4))))}]");
    }
}
