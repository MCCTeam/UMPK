using System.Globalization;
using System.Text.RegularExpressions;
using Umpk.Client.Events;
using Umpk.Client.State;
using Umpk.Commands;
using Umpk.Game.Dialogs;
using Umpk.Game.Players;
using Umpk.Game.Scoreboard;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.IntegrationTests;

public sealed partial class ServerContentSweepLiveTests
{
    /// <summary>The particle options of the types that take options; every other type is written by name alone.</summary>
    private static string ParticleArgument(string type) => type + type["minecraft:".Length..] switch
    {
        "block" or "block_marker" or "falling_dust" or "dust_pillar" or "block_crumble" => "{block_state:{id:\"minecraft:oak_stairs\",properties:{facing:\"west\"}}}",
        "dust" => "{color:[0.25,0.5,1.0],scale:1.5}",
        "dust_color_transition" => "{from_color:[0.25,0.5,1.0],to_color:[1.0,0.0,0.5],scale:2.0}",
        "entity_effect" or "tinted_leaves" or "flash" => "{color:[0.25,0.5,0.75,1.0]}",
        "effect" or "instant_effect" => "{color:[0.25,0.5,0.75],power:0.5}",
        "dragon_breath" => "{power:0.5}",
        "sculk_charge" => "{roll:0.75}",
        "shriek" => "{delay:7}",
        "item" => "{item:{id:\"minecraft:diamond_sword\",components:{\"minecraft:damage\":4}}}",
        "vibration" => "{destination:{type:\"minecraft:block\",pos:[1,-60,2]},arrival_in_ticks:30}",
        "trail" => "{target:[1.0,-59.0,3.0],color:16711935,duration:20}",
        "geyser" or "geyser_plume" => "{water_blocks:3}",
        "geyser_base" or "geyser_poof" => "{water_blocks:3,burst_impulse_base:0.5}",
        "current_down" => "{radius:0.5}",
        "bubble_column_up" => string.Empty,
        _ => string.Empty,
    };

    /// <summary>Everything a command can show a player: particles, sounds, effects, titles, boss bars, scoreboards, teams, the border, time, weather, game rules, dialogs, advancements, recipes and waypoints.</summary>
    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task EveryPlayerFacingCommand(string versionName, int protocol)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        CancellationToken ct = timeout.Token;
        await using ServerContentSweep sweep = await ServerContentSweep.StartAsync(output, versionName, protocol, 5, "commands", ct);

        await sweep.StepAsync("particles", async () =>
        {
            IReadOnlyList<(string Name, int Id)> types = sweep.Reports.Registry("particle_type");
            var refused = new List<string>();
            foreach ((string name, int id) in types)
            {
                string log = await sweep.CommandAsync($"particle {ParticleArgument(name)} 1.5 -58.25 2.5 0.125 0.25 0.5 0.75 {(id % 9) + 1} force {Self}", ct);
                if (!log.Contains("Displaying particle", StringComparison.Ordinal))
                {
                    refused.Add($"{name}: {log.Trim()}");
                    continue;
                }

                var packet = sweep.Last<ClientboundLevelParticlesPacket>("play/level_particles");
                sweep.Check(
                    packet is { X: 1.5, Y: -58.25, Z: 2.5, XDist: 0.125f, YDist: 0.25f, ZDist: 0.5f, MaxSpeed: 0.75f } && packet.Count == (id % 9) + 1 && packet.Particle.TypeId == id,
                    "particle fields", () => $"{name}#{id}: {packet}");
            }

            sweep.Note($"particle types={types.Count}");
            sweep.Check(refused.Count == 0, "the server refused a particle", () => string.Join("; ", refused));
        }, ct);

        await sweep.StepAsync("sounds", async () =>
        {
            var heard = new List<SoundPlayed>();
            using IDisposable subscription = sweep.Client.Events.Subscribe<SoundPlayed>(heard.Add);
            IReadOnlyList<(string Name, int Id)> sounds = sweep.Reports.Registry("sound_event");
            await sweep.CommandAsync($"tp {Self} 8.5 -60 8.5", ct);
            foreach ((string Name, int Id)[] chunk in sounds.Chunk(150))
            {
                heard.Clear();
                string log = await sweep.CommandsAsync(chunk.Select(static s => $"playsound {s.Name} block {Self} 8.5 -60 8.5 0.5 1.5"), ct);
                // The command sends the sound by name, also for a registered one.
                string?[] names = [.. heard.Where(static h => h.Volume == 0.5f && h.Pitch == 1.5f && h.Position == new Vec3d(8.5, -60, 8.5)).Select(static h => h.SoundName)];
                sweep.Check(names.SequenceEqual(chunk.Select(static s => s.Name)), "sound names", () => $"{chunk.Length} played, {names.Length} heard, first wrong {chunk.Where((s, i) => i >= names.Length || names[i] != s.Name).FirstOrDefault()}; first event {heard.FirstOrDefault()}; console {log[..Math.Min(log.Length, 300)]}");
            }

            heard.Clear();
            await sweep.CommandAsync($"playsound sweep:custom voice {Self} 8.5 -60 8.5 3 0.5 0.1", ct);
            sweep.Check(heard is [{ SoundName: "sweep:custom", Volume: 3f, Pitch: 0.5f }], "custom sound", () => string.Join(',', heard));
            foreach (string stop in new[] { string.Empty, " block", " * minecraft:block.stone.break", " voice sweep:custom" })
                await sweep.ExpectAsync($"stopsound {Self}{stop}", "Stopped", ct);

        }, ct);

        await sweep.StepAsync("effects", async () =>
        {
            foreach ((string name, int id) in sweep.Reports.Registry("mob_effect"))
            {
                if (name is "minecraft:instant_damage" or "minecraft:instant_health" or "minecraft:saturation")
                {
                    await sweep.CommandAsync($"effect give {Self} {name} 1 0", ct);
                    continue;
                }

                int amplifier = id % 4;
                await sweep.ExpectAsync($"effect give {Self} {name} {(id % 2 == 0 ? "infinite" : "77")} {amplifier} {(id % 3 == 0 ? "true" : "false")}", "Applied", ct);
                ActiveEffect? effect = await sweep.ReadAsync(s => s.Self.ActiveEffects.GetValueOrDefault(id), ct);
                sweep.Check(
                    effect is not null && effect.Amplifier == amplifier && (id % 2 == 0 ? effect.IsInfinite : effect.Duration is > 1400 and <= 1540) && ((effect.Flags & 2) == 0) == (id % 3 == 0),
                    "effect", () => $"{name}#{id} amplifier {amplifier}: client {effect}");
                await sweep.ExpectAsync($"effect clear {Self} {name}", "Removed", ct);
                sweep.Check(await sweep.ReadAsync(s => !s.Self.ActiveEffects.ContainsKey(id), ct), "effect removal", () => name);
            }
        }, ct);

        await sweep.StepAsync("titles", async () =>
        {
            string title = string.Empty, subtitle = string.Empty, bar = string.Empty;
            TitleTimesChanged? times = null;
            var cleared = new List<bool>();
            using IDisposable a = sweep.Client.Events.Subscribe<TitleChanged>(e => title = Text(e.Text));
            using IDisposable b = sweep.Client.Events.Subscribe<SubtitleChanged>(e => subtitle = Text(e.Text));
            using IDisposable c = sweep.Client.Events.Subscribe<ActionBarChanged>(e => bar = Text(e.Text));
            using IDisposable d = sweep.Client.Events.Subscribe<TitleTimesChanged>(e => times = e);
            using IDisposable f = sweep.Client.Events.Subscribe<TitlesCleared>(e => cleared.Add(e.ResetTimes));
            await sweep.CommandAsync($"title {Self} title {{text:\"T\",color:\"red\",bold:true}}", ct);
            await sweep.CommandAsync($"title {Self} subtitle [{{text:\"S\"}},{{selector:\"{Self}\"}}]", ct);
            await sweep.CommandAsync($"title {Self} actionbar {{translate:\"block.minecraft.stone\"}}", ct);
            await sweep.CommandAsync($"title {Self} times 1s 30 2s", ct);
            await sweep.CommandAsync($"title {Self} clear", ct);
            await sweep.CommandAsync($"title {Self} reset", ct);
            sweep.CheckEqual("T(red,bold)", title, "title");
            sweep.Check(subtitle.StartsWith("S/UmpkSweep(", StringComparison.Ordinal), "subtitle", () => subtitle);
            sweep.CheckEqual("<block.minecraft.stone||>", bar, "action bar");
            sweep.CheckEqual(new TitleTimesChanged(20, 30, 40), times, "title times");
            sweep.Check(cleared.SequenceEqual([false, true]), "title clear and reset", () => string.Join(',', cleared));
        }, ct);

        await sweep.StepAsync("boss bars", async () =>
        {
            await sweep.CommandAsync("bossbar add sweep:b {text:\"Bar\",color:\"green\"}", ct);
            await sweep.CommandAsync($"bossbar set sweep:b players {Self}", ct);
            await CheckBarAsync("Bar(green)", 0f, BossBarColor.White, BossBarOverlay.Progress);
            await sweep.CommandAsync("bossbar set sweep:b max 200", ct);
            await sweep.CommandAsync("bossbar set sweep:b value 50", ct);
            await CheckBarAsync("Bar(green)", 0.25f, BossBarColor.White, BossBarOverlay.Progress);
            await sweep.CommandAsync("bossbar set sweep:b name \"Other\"", ct);
            foreach (BossBarColor color in Enum.GetValues<BossBarColor>().Where(static c => c != BossBarColor.White))
            {
                await sweep.ExpectAsync($"bossbar set sweep:b color {color.ToString().ToLowerInvariant()}", "changed color", ct);
                await CheckBarAsync("Other", 0.25f, color, BossBarOverlay.Progress);
            }

            BossBarColor last = Enum.GetValues<BossBarColor>().Last(static c => c != BossBarColor.White);
            foreach (BossBarOverlay overlay in Enum.GetValues<BossBarOverlay>().Where(static o => o != BossBarOverlay.Progress))
            {
                await sweep.ExpectAsync($"bossbar set sweep:b style {overlay.ToString().ToLowerInvariant().Replace("notched", "notched_", StringComparison.Ordinal)}", "changed style", ct);
                await CheckBarAsync("Other", 0.25f, last, overlay);
            }

            await sweep.CommandAsync("bossbar set sweep:b visible false", ct);
            sweep.CheckEqual(0, await sweep.ReadAsync(static s => s.BossBars.Count, ct), "hidden boss bar");
            await sweep.CommandAsync("bossbar set sweep:b visible true", ct);
            sweep.CheckEqual(1, await sweep.ReadAsync(static s => s.BossBars.Count, ct), "shown boss bar");
            await sweep.CommandAsync("bossbar remove sweep:b", ct);
            sweep.CheckEqual(0, await sweep.ReadAsync(static s => s.BossBars.Count, ct), "removed boss bar");
        }, ct);

        await sweep.StepAsync("scoreboard", async () =>
        {
            await sweep.ExpectAsync("scoreboard objectives add obj dummy {text:\"Obj\",color:\"aqua\"}", "Created new objective", ct);
            sweep.Check(await sweep.ReadAsync(static s => !s.Scoreboard.TryGetObjective("obj", out _), ct), "an objective without a display slot is not sent", static () => "the client knows it");
            await sweep.CommandAsync("scoreboard objectives setdisplay sidebar obj", ct);
            await sweep.CommandAsync("scoreboard objectives setdisplay list obj", ct);
            await sweep.CommandAsync("scoreboard objectives setdisplay below_name obj", ct);
            sweep.CheckEqual("Obj(aqua)", await sweep.ReadAsync(static s => s.Scoreboard.TryGetObjective("obj", out Objective? o) ? Text(o.DisplayName) : "missing", ct), "objective name");
            foreach (DisplaySlot slot in new[] { DisplaySlot.Sidebar, DisplaySlot.List, DisplaySlot.BelowName })
                sweep.CheckEqual("obj", await sweep.ReadAsync(s => s.Scoreboard.TryGetDisplay(slot, out string? name) ? name : "none", ct), "display slot " + slot);

            await sweep.CommandAsync($"scoreboard players set {Self} obj 41", ct);
            await sweep.CommandAsync($"scoreboard players add {Self} obj 1", ct);
            await sweep.CommandAsync("scoreboard players set #fake obj -2147483648", ct);
            sweep.CheckEqual((42, int.MinValue), await sweep.ReadAsync(static s => (Score(s, Self), Score(s, "#fake")), ct), "scores");
            foreach ((string format, string expected) in new[]
            {
                ("blank", "blank"), ("fixed {text:\"F\",color:\"red\"}", "fixed"), ("styled {color:\"gold\",bold:true}", "styled"),
            })
            {
                await sweep.ExpectAsync($"scoreboard objectives modify obj numberformat {format}", "number format", ct);
                sweep.Check(sweep.Last<ClientboundSetObjectivePacket>("play/set_objective")?.NumberFormat is not null, "objective number format " + expected, () => $"{sweep.Last<ClientboundSetObjectivePacket>("play/set_objective")}");
                await sweep.ExpectAsync($"scoreboard players display numberformat {Self} obj {format}", "number format", ct);
                sweep.Check(sweep.Last<ClientboundSetScorePacket>("play/set_score")?.NumberFormat is not null, "score number format " + expected, () => $"{sweep.Last<ClientboundSetScorePacket>("play/set_score")}");
            }

            await sweep.CommandAsync("scoreboard objectives modify obj numberformat", ct);
            sweep.Check(sweep.Last<ClientboundSetObjectivePacket>("play/set_objective") is { NumberFormat: null }, "cleared number format", () => $"{sweep.Last<ClientboundSetObjectivePacket>("play/set_objective")}");
            await sweep.CommandAsync($"scoreboard players display name {Self} obj {{text:\"Shown\"}}", ct);
            sweep.Check(sweep.Last<ClientboundSetScorePacket>("play/set_score")?.DisplayName is { } shown && Text(shown) == "Shown", "score display name", () => $"{sweep.Last<ClientboundSetScorePacket>("play/set_score")}");
            await sweep.CommandAsync("scoreboard objectives modify obj rendertype hearts", ct);
            await sweep.CommandAsync("scoreboard objectives modify obj displayname \"Renamed\"", ct);
            sweep.CheckEqual("Renamed Hearts", await sweep.ReadAsync(static s => s.Scoreboard.TryGetObjective("obj", out Objective? o) ? $"{Text(o.DisplayName)} {o.RenderType}" : "missing", ct), "changed objective");
            await sweep.CommandAsync("scoreboard players reset #fake obj", ct);
            sweep.CheckEqual(false, await sweep.ReadAsync(static s => s.Scoreboard.TryGetScore("obj", "#fake", out _), ct), "reset score");
            await sweep.CommandAsync("scoreboard objectives add health health", ct);
            await sweep.CommandAsync("scoreboard objectives setdisplay list health", ct);
            await sweep.CommandAsync("scoreboard objectives setdisplay sidebar.team.red obj", ct);
            await sweep.CommandAsync("scoreboard objectives setdisplay below_name", ct);
            sweep.CheckEqual("none", await sweep.ReadAsync(static s => s.Scoreboard.TryGetDisplay(DisplaySlot.BelowName, out string? name) ? name : "none", ct), "cleared display slot");
            await sweep.CommandAsync("scoreboard objectives remove obj", ct);
            await sweep.CommandAsync("scoreboard objectives remove health", ct);
            sweep.CheckEqual(0, await sweep.ReadAsync(static s => s.Scoreboard.Objectives.Count, ct), "removed objectives");
        }, ct);

        await sweep.StepAsync("teams", async () =>
        {
            await sweep.CommandsAsync(
            [
                "team add tt {text:\"Team\",color:\"blue\"}", "team modify tt color red", "team modify tt prefix {text:\"[\",bold:true}", "team modify tt suffix \"]\"",
                "team modify tt friendlyFire false", "team modify tt seeFriendlyInvisibles true", "team modify tt nametagVisibility hideForOtherTeams", "team modify tt collisionRule pushOwnTeam",
                $"team join tt {Self}", "team join tt #other",
            ], ct);
            string state = await sweep.ReadAsync(static s => s.Scoreboard.TryGetTeam("tt", out Team? t)
                ? $"{Text(t.DisplayName)} {Text(t.Prefix)} {Text(t.Suffix)} ff={t.AllowFriendlyFire} inv={t.CanSeeFriendlyInvisibles} {t.NameTagVisibility} {t.CollisionRule} {string.Join('+', t.Members.Order(StringComparer.Ordinal))}"
                : "missing", ct);
            sweep.CheckEqual($"Team(blue) [(bold) ] ff=False inv=True {NameTagVisibility.HideForOtherTeams} {CollisionRule.PushOwnTeam} #other+{Self}", state, "team");
            await sweep.CommandAsync("team leave #other", ct);
            sweep.CheckEqual(Self, await sweep.ReadAsync(static s => s.Scoreboard.TryGetTeam("tt", out Team? t) ? string.Join('+', t.Members) : "missing", ct), "team members after a leave");
            await sweep.CommandAsync("team modify tt color reset", ct);
            await sweep.CommandAsync("team remove tt", ct);
            sweep.CheckEqual(0, await sweep.ReadAsync(static s => s.Scoreboard.Teams.Count, ct), "removed team");
        }, ct);

        await sweep.StepAsync("border", async () =>
        {
            await sweep.CommandsAsync(["worldborder center 12.5 -7.25", "worldborder set 500", "worldborder warning distance 9", "worldborder warning time 21"], ct);
            string border = await sweep.ReadAsync(static s => $"{F(s.World.Border.CenterX)} {F(s.World.Border.CenterZ)} {F(s.World.Border.Size)} {s.World.Border.WarningBlocks}", ct);
            sweep.CheckEqual("12.5 -7.25 500 9", border, "world border");
            await sweep.CommandAsync("worldborder set 700 10s", ct);
            await Task.Delay(3_000, ct);
            Match server = Regex.Match(await sweep.CommandAsync("worldborder get", ct), @"currently ([\d.]+)");
            double client = await sweep.ReadAsync(static s => s.World.Border.Size, ct);
            sweep.Check(server.Success && Math.Abs(client - double.Parse(server.Groups[1].Value, CultureInfo.InvariantCulture)) < 8, "moving world border", () => $"client {client}, server {server.Value}");
            await sweep.CommandsAsync(["worldborder set 59999968", "worldborder center 0 0"], ct);
        }, ct);

        await sweep.StepAsync("time and weather", async () =>
        {
            await sweep.CommandAsync("time set 13579", ct);
            await Task.Delay(1_200, ct);
            await sweep.BarrierAsync(ct);
            sweep.CheckEqual(13_579L, await sweep.ReadAsync(static s => s.World.TimeOfDay, ct), "time of day");
            Match gameTime = Regex.Match(await sweep.CommandAsync("time query gametime", ct), @"is (\d+) tick");
            long age = await sweep.ReadAsync(static s => s.World.WorldAge, ct);
            sweep.Check(gameTime.Success && Math.Abs(age - long.Parse(gameTime.Groups[1].Value, CultureInfo.InvariantCulture)) <= 25, "world age", () => $"client {age}, server {gameTime.Value}");
            await sweep.CommandAsync("time rate 2.5", ct);
            await sweep.CommandAsync("time rate 1", ct);
            await sweep.CommandAsync("time pause", ct);
            await sweep.CommandAsync("time resume", ct);
            await sweep.CommandAsync("gamerule minecraft:advance_weather true", ct);
            await sweep.ExpectAsync("weather thunder", "thunder", ct);
            sweep.Check(await sweep.UntilAsync(static s => s.World.RainLevel > 0.9f && s.World.ThunderLevel > 0.9f, ct, 12), "thunderstorm", static () => "the levels did not rise");
            await sweep.ExpectAsync("weather clear", "clear", ct);
            sweep.Check(await sweep.UntilAsync(static s => s.World.RainLevel < 0.1f && s.World.ThunderLevel < 0.1f, ct, 12), "clear weather", static () => "the levels did not fall");
        }, ct);

        await sweep.StepAsync("player state", async () =>
        {
            foreach ((string mode, GameMode expected) in new[] { ("survival", GameMode.Survival), ("adventure", GameMode.Adventure), ("spectator", GameMode.Spectator), ("creative", GameMode.Creative) })
            {
                await sweep.CommandAsync($"gamemode {mode} {Self}", ct);
                sweep.CheckEqual((expected, mode is "creative" or "spectator"), await sweep.ReadAsync(static s => (s.Self.GameMode, s.Self.MayFly), ct), "game mode " + mode);
                sweep.CheckEqual(expected, await sweep.ReadAsync(static s => s.TabList.TryGet(ServerContentSweep.PlayerId, out TabListEntry? e) ? e.GameMode : (GameMode)(-1), ct), "tab list game mode");
            }

            await sweep.CommandAsync($"experience set {Self} 31 levels", ct);
            await sweep.CommandAsync($"experience set {Self} 56 points", ct);
            sweep.Check(await sweep.ReadAsync(static s => s.Self.ExperienceLevel == 31 && Math.Abs(s.Self.ExperienceProgress - (56f / 121f)) < 1e-4, ct), "experience", static () => "expected level 31 and 56 of the 121 points");
            foreach (string difficulty in new[] { "peaceful", "easy", "hard", "normal" })
                await sweep.ExpectAsync("difficulty " + difficulty, "has been set to", ct);

            await sweep.CommandAsync("setworldspawn 20 -60 -30 90 10", ct);
            sweep.Check(await sweep.UntilAsync(static s => s.Server.WorldSpawn is { Position: { X: 20, Y: -60, Z: -30 }, Angle: 90f }, ct, 3), "world spawn", static () => "expected 20 -60 -30 at 90 degrees");
            await sweep.CommandAsync($"spawnpoint {Self} 5 -60 5", ct);
            await sweep.CommandAsync($"tp {Self} 30.5 -60 -12.25 45 -10", ct);
            string position = await sweep.ReadAsync(static s => $"{F(s.Self.Position.X)} {F(s.Self.Position.Y)} {F(s.Self.Position.Z)} {F(s.Self.Yaw)} {F(s.Self.Pitch)}", ct);
            sweep.CheckEqual("30.5 -60 -12.25 45 -10", position, "teleport");
            await sweep.CommandAsync($"execute as {Self} at @s run tp @s ~1 ~2 ~-1 ~10 ~5", ct);
            position = await sweep.ReadAsync(static s => $"{F(s.Self.Position.X)} {F(s.Self.Position.Y)} {F(s.Self.Position.Z)} {F(s.Self.Yaw)} {F(s.Self.Pitch)}", ct);
            sweep.CheckEqual("31.5 -58 -13.25 55 -5", position, "relative teleport");
            await sweep.ExpectAsync($"rotate {Self} 120 30", "Rotated", ct);
            sweep.CheckEqual("120 30", await sweep.ReadAsync(static s => $"{F(s.Self.Yaw)} {F(s.Self.Pitch)}", ct), "rotate");
            await sweep.ExpectAsync($"rotate {Self} facing 31.5 -56.38 0", "Rotated", ct);
            await sweep.CommandAsync($"tp {Self} 8.5 -60 8.5 facing 12.5 -57 20.5", ct);
            (float yaw, float pitch) = await sweep.ReadAsync(static s => (s.Self.Yaw, s.Self.Pitch), ct);

            // The console anchor is the feet, and the target is 4 east, 3 up and 12 south: the yaw is -atan(4 / 12) and the pitch is -atan(3 / sqrt(160)).
            sweep.Check(Math.Abs(yaw + 18.43495f) < 0.001f && Math.Abs(pitch + 13.34236f) < 0.001f, "look at", () => $"{F(yaw)} {F(pitch)}");
        }, ct);

        await sweep.StepAsync("tick rate", async () =>
        {
            await sweep.CommandAsync("tick rate 33", ct);
            sweep.CheckEqual(new ClientboundTickingStatePacket(33f, false), sweep.Last<ClientboundTickingStatePacket>("play/ticking_state"), "tick rate");
            await sweep.CommandAsync("tick freeze", ct);
            sweep.CheckEqual(new ClientboundTickingStatePacket(33f, true), sweep.Last<ClientboundTickingStatePacket>("play/ticking_state"), "tick freeze");
            await sweep.CommandAsync("tick step 5", ct);
            await sweep.CommandAsync("tick unfreeze", ct);
            await sweep.CommandAsync("tick rate 20", ct);
            await sweep.CommandAsync("tick sprint 20", ct);
        }, ct);

        await sweep.StepAsync("dialogs", async () =>
        {
            const string inputs = "inputs:[{key:\"t\",type:\"minecraft:text\",label:\"L\",initial:\"init\",max_length:40,multiline:{max_lines:3,height:50}},{key:\"b\",type:\"minecraft:boolean\",label:\"B\",initial:true},{key:\"o\",type:\"minecraft:single_option\",label:\"O\",options:[{id:\"x\",display:\"X\"},{id:\"y\",initial:true}]},{key:\"n\",type:\"minecraft:number_range\",label:\"N\",start:1.0f,end:9.0f,step:2.0f,initial:3.0f}]";
            const string body = "body:[{type:\"minecraft:plain_message\",contents:{text:\"msg\",color:\"red\"},width:123},{type:\"minecraft:item\",item:{id:\"minecraft:diamond\",count:2},description:{contents:\"desc\"}}]";
            (string Snbt, string Type, int Inputs, int Body, int Buttons)[] dialogs =
            [
                ($"{{type:\"minecraft:notice\",title:{{text:\"N\",bold:true}},external_title:\"ext\",can_close_with_escape:false,pause:false,after_action:\"none\",{body},{inputs},action:{{label:\"ok\",tooltip:\"tip\",width:99,action:{{type:\"minecraft:dynamic/custom\",id:\"sweep:x\",additions:{{k:1b}}}}}}}}", "notice", 4, 2, 1),
                ("{type:\"minecraft:confirmation\",title:\"C\",yes:{label:\"y\",action:{type:\"minecraft:run_command\",command:\"/say y\"}},no:{label:\"n\",action:{type:\"minecraft:open_url\",url:\"https://example.com/\"}}}", "confirmation", 0, 0, 2),
                ("{type:\"minecraft:multi_action\",title:\"M\",columns:3,actions:[{label:\"1\",action:{type:\"minecraft:dynamic/run_command\",template:\"say $(t)\"}},{label:\"2\",action:{type:\"minecraft:copy_to_clipboard\",value:\"v\"}},{label:\"3\",action:{type:\"minecraft:suggest_command\",command:\"s\"}},{label:\"4\",action:{type:\"minecraft:custom\",id:\"sweep:c\",payload:{a:1}}}],exit_action:{label:\"exit\"},inputs:[{key:\"t\",type:\"minecraft:text\",label:\"L\"}]}", "multi_action", 1, 0, 4),
                ("{type:\"minecraft:server_links\",title:\"S\",columns:1,button_width:77}", "server_links", 0, 0, 0),
                ("{type:\"minecraft:dialog_list\",title:\"D\",dialogs:[{type:\"minecraft:notice\",title:\"inner\"}]}", "dialog_list", 0, 0, 0),
            ];
            foreach ((string snbt, string type, int inputCount, int bodyCount, int buttons) in dialogs)
            {
                await sweep.ExpectAsync($"dialog show {Self} {snbt}", "Displayed dialog", ct);
                string shown = await sweep.ReadAsync(static s => s.Dialogs.Current is { } d ? $"{d.Type.Path} {d.Inputs.Count} {d.Body.Count} {d.Buttons.Count}" : "none", ct);
                sweep.CheckEqual($"{type} {inputCount} {bodyCount} {buttons}", shown, "dialog " + type);
                if (type == "notice")
                {
                    string details = await sweep.ReadAsync(static s => s.Dialogs.Current is { } d
                        ? $"{Text(d.Title)} {(d.ExternalTitle is null ? "-" : Text(d.ExternalTitle))} {d.CanCloseWithEscape} {string.Join(',', d.Inputs.Select(static i => $"{i.Key}:{i.Kind}:{i.InitialValue}"))} {d.Buttons[0].Width} {d.Buttons[0].Action?.Kind} {d.Buttons[0].Action?.Id}"
                        : "none", ct);
                    sweep.CheckEqual($"N(bold) ext False t:{DialogInputKind.Text}:init,b:{DialogInputKind.Boolean}:true,o:{DialogInputKind.SingleOption}:y,n:{DialogInputKind.NumberRange}:3 99 {DialogActionKind.DynamicCustom} sweep:x", details, "dialog fields");
                }
            }

            foreach (string id in new[] { "minecraft:server_links", "minecraft:custom_options", "minecraft:quick_actions" })
            {
                await sweep.ExpectAsync($"dialog show {Self} {id}", "Displayed dialog", ct);
                sweep.Check(await sweep.ReadAsync(static s => s.Dialogs.IsShowing, ct), "registry dialog", () => id);
            }

            await sweep.ExpectAsync($"dialog clear {Self}", "Cleared dialog", ct);
            sweep.CheckEqual(false, await sweep.ReadAsync(static s => s.Dialogs.IsShowing, ct), "cleared dialog");
        }, ct);

        // Before the advancements, because a granted recipe advancement unlocks its recipe.
        await sweep.StepAsync("recipes", async () =>
        {
            string log = await sweep.CommandAsync($"recipe give {Self} *", ct);
            Match given = Regex.Match(log, @"Unlocked (\d+) recipe");
            (int ids, int displays, int opaque) = await sweep.ReadAsync(static s => (s.Recipes.UnlockedRecipeIds.Count, s.Recipes.Displays.Count, s.Recipes.OpaqueAdditions), ct);
            sweep.Note($"recipes: server '{log.Trim()}', client has {ids} ids, {displays} displays, {opaque} opaque");
            sweep.Check(given.Success && displays > 0 && opaque == 0, "unlocked recipes", () => $"{displays} displays, {opaque} opaque, server {log.Trim()}");
            sweep.CheckEqual(displays, ids, "ids of the unlocked recipes");
            log = await sweep.CommandAsync($"recipe take {Self} *", ct);
            (ids, displays, int names) = await sweep.ReadAsync(static s => (s.Recipes.UnlockedRecipeIds.Count, s.Recipes.Displays.Count, s.Recipes.UnlockedRecipes.Count), ct);
            sweep.Check(ids == 0 && displays == 0 && names == 0, "taken recipes", () => $"the client keeps {ids} ids, {displays} displays and {names} names; server {log.Trim()}");
        }, ct);

        await sweep.StepAsync("advancements", async () =>
        {
            // Root advancements without progress are hidden until their tree becomes visible, so the full list needs a grant of everything.
            string log = await sweep.CommandAsync($"advancement grant {Self} everything", ct);
            Match granted = Regex.Match(log, @"Granted (\d+) advancements");
            await sweep.BarrierAsync(ct);
            string[] withDisplay = [.. sweep.Reports.DataPackEntries("advancement").Where(static a => !a.StartsWith("minecraft:recipes/", StringComparison.Ordinal))];
            (int count, string[] missing, int incomplete) = await sweep.ReadAsync(s => (
                s.Advancements.Advancements.Count,
                withDisplay.Where(a => !s.Advancements.TryGetAdvancement(Identifier.Parse(a), out _)).ToArray(),
                s.Advancements.Advancements.Count(a => a.Requirements.Any(r => !r.Any(c => s.Advancements.GetProgress(a.Id).GetValueOrDefault(c) is not null)))), ct);
            sweep.Note($"advancements: server granted {granted.Groups[1].Value}, client knows {count}, in the data pack {sweep.Reports.DataPackEntries("advancement").Count}");
            sweep.Check(missing.Length == 0, "advancements the client lacks", () => string.Join(' ', missing));
            sweep.Check(incomplete == 0, "granted advancements without progress", () => $"{incomplete} of {count}");
            string story = await sweep.ReadAsync(static s => s.Advancements.TryGetAdvancement(Identifier.Parse("minecraft:story/mine_diamond"), out Advancement? a) ? $"{a.ParentId} {(a.Display is null ? "-" : Text(a.Display.Title))} {string.Join(',', a.Criteria)}" : "missing", ct);
            sweep.CheckEqual("minecraft:story/iron_tools <advancements.story.mine_diamond.title||> diamond", story, "advancement fields");
            await sweep.CommandAsync($"advancement revoke {Self} only minecraft:story/mine_diamond", ct);
            sweep.Check(await sweep.ReadAsync(static s => s.Advancements.GetProgress(Identifier.Parse("minecraft:story/mine_diamond")).GetValueOrDefault("diamond") is null, ct), "revoked advancement", static () => "the client still has the criterion");
            await sweep.CommandAsync($"advancement grant {Self} only minecraft:story/mine_diamond diamond", ct);
            sweep.Check(await sweep.ReadAsync(static s => s.Advancements.GetProgress(Identifier.Parse("minecraft:story/mine_diamond")).GetValueOrDefault("diamond") is { } at && Math.Abs((DateTimeOffset.UtcNow - at).TotalMinutes) < 2, ct), "criterion time", static () => "the client has no current time for the criterion");
            await sweep.CommandAsync($"advancement revoke {Self} everything", ct);
        }, ct);

        await sweep.StepAsync("waypoints", async () =>
        {
            // The form depends on the distance: a block position inside the view, a chunk outside it, an angle beyond 332 blocks.
            await sweep.CommandAsync("forceload add 200 200", ct);
            await sweep.CommandAsync("forceload add 600 600", ct);
            await sweep.CommandAsync($"summon pig 20 -60 20 {{{SweepUuidNbt(900)},NoAI:1b,NoGravity:1b,Tags:[\"wp\"]}}", ct);
            await sweep.ExpectAsync("attribute @e[tag=wp,limit=1] minecraft:waypoint_transmit_range base set 100000", "set to", ct);
            foreach ((string where, string expected, int x, int z) in new[] { ("20 -60 20", "Vec3i", 20, 20), ("200 -60 200", "Chunk", 12, 12), ("600 -60 600", "Azimuth", 0, 0), ("21 -60 22", "Vec3i", 21, 22) })
            {
                await sweep.CommandAsync($"tp @e[tag=wp] {where}", ct);
                await Task.Delay(500, ct);
                await sweep.BarrierAsync(ct);
                var packet = sweep.Last<ClientboundWaypointPacket>("play/waypoint");
                sweep.Check(packet is not null && packet.Kind.ToString() == expected && packet.IdentifierUuid == SweepUuid(900) && (expected == "Azimuth" || (packet.X == x && packet.Z == z)), "waypoint " + expected, () => $"{where}: {packet}");
            }

            await sweep.ExpectAsync("waypoint modify @e[tag=wp,limit=1] color hex 12AB34", "color", ct);
            sweep.CheckEqual(0x12AB34, (sweep.Last<ClientboundWaypointPacket>("play/waypoint")?.IconColor ?? 0) & 0xFFFFFF, "waypoint color");
            await sweep.ExpectAsync("waypoint modify @e[tag=wp,limit=1] style set minecraft:bowtie", "style", ct);
            sweep.CheckEqual("minecraft:bowtie", sweep.Last<ClientboundWaypointPacket>("play/waypoint")?.IconStyle.ToString(), "waypoint style");
            await sweep.CommandAsync("kill @e[type=!player]", ct);
            await Task.Delay(1_200, ct);
            await sweep.BarrierAsync(ct);
            sweep.CheckEqual("Untrack", sweep.Last<ClientboundWaypointPacket>("play/waypoint")?.Operation.ToString(), "removed waypoint");
        }, ct);

        await sweep.StepAsync("resource packs and post effects", async () =>
        {
            foreach (string effect in new[] { "creeper", "invert", "spider" })
                await sweep.CommandAsync($"posteffect add {Self} minecraft:{effect}", ct);

            string list = await sweep.CommandAsync($"posteffect list {Self}", ct);
            string[] server = [.. Regex.Matches(Regex.Split(list, @"post effect(?:s|\(s\)):").ElementAtOrDefault(1) ?? string.Empty, @"[a-z_]+:[a-z_/]+|\b(?:creeper|invert|spider)\b").Select(static m => m.Value.Replace("minecraft:", string.Empty, StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
            string[] client = [.. (sweep.Last<ClientboundPostEffectsPacket>("play/post_effects")?.Effects ?? []).Select(static e => e.Path).Order(StringComparer.Ordinal)];
            sweep.Check(server.SequenceEqual(client), "post effects", () => $"server {list.Trim()}, client {string.Join(',', client)}");
            await sweep.CommandAsync($"posteffect clear {Self}", ct);
        }, ct);

        await sweep.StepAsync("game rules", async () =>
        {
            foreach ((string rule, int _) in sweep.Reports.Registry("game_rule"))
            {
                Match value = Regex.Match(await sweep.CommandAsync($"gamerule {rule}", ct), @"(?:to|is currently set to):? ?(\S+)\s*$", RegexOptions.Multiline);
                if (!value.Success || rule is "minecraft:random_tick_speed" or "minecraft:spawn_mobs")
                    continue;

                string other = value.Groups[1].Value switch { "true" => "false", "false" => "true", var number => number };
                await sweep.CommandAsync($"gamerule {rule} {other}", ct);
                await sweep.CommandAsync($"gamerule {rule} {value.Groups[1].Value}", ct);
            }
        }, ct);

        await sweep.StepAsync("chat forms", async () =>
        {
            foreach (string command in new[]
            {
                $"tellraw {Self} {{text:\"raw\",hover_event:{{action:\"show_item\",id:\"minecraft:diamond_sword\",components:{{\"minecraft:damage\":3}}}}}}",
                $"tellraw {Self} [{{nbt:\"Health\",entity:\"{Self}\"}},{{score:{{name:\"{Self}\",objective:\"none\"}}}},{{keybind:\"key.jump\"}},{{object:\"atlas\",atlas:\"minecraft:blocks\",sprite:\"minecraft:block/stone\"}},{{object:\"player\",player:{{name:\"Steve\"}}}}]",
                $"tell {Self} whisper", "say @a hello", "me waves",
                $"execute as {Self} run say from the player", $"execute as {Self} run me waves too", $"execute as {Self} run teammsg nobody",
            })
                await sweep.CommandAsync(command, ct);

            // A reload sends the tags, the recipes and the command tree again.
            await sweep.CommandAsync("reload", ct);
            sweep.Check(await sweep.UntilAsync(_ => sweep.SeenCount("play/update_tags") > 0 && sweep.SeenCount("play/update_recipes") > 1, ct, 15), "reload", static () => "no update_tags and update_recipes");
            await sweep.Client.Actions.Chat.SendChatAsync("plain chat from the client", ct);
            await sweep.Client.Actions.Chat.SendCommandAsync("list", ct);
            await sweep.BarrierAsync(ct);
        }, ct);

        await sweep.StepAsync("command tree and completion", async () =>
        {
            await CompareCommandTreeAsync(sweep, ct);
            var incomplete = new List<string>();
            foreach ((string input, string expected) in new[]
            {
                ("gamemode cre", "creative"), ("effect give @s minecraft:spe", "minecraft:speed"), ("give @s minecraft:diamond_sw", "minecraft:diamond_sword"), ("setblock ~ ~ ~ minecraft:oak_st", "minecraft:oak_stairs"),
                ("summon minecraft:warde", "minecraft:warden"), ("advancement grant @s only minecraft:story/mine_d", "minecraft:story/mine_diamond"), ("bossbar set ", string.Empty), ("tp Umpk", "UmpkSweep"),
                ("particle minecraft:dus", "minecraft:dust"), ("enchant @s minecraft:sharp", "minecraft:sharpness"), ("execute in minecraft:the_n", "minecraft:the_nether"), ("locate biome minecraft:plai", "minecraft:plains"),
                ("playsound minecraft:block.stone.bre", "minecraft:block.stone.break"), ("attribute @s minecraft:max_h", "minecraft:max_health"), ("loot give @s loot minecraft:chests/igl", "minecraft:chests/igloo_chest"),
                ("recipe give @s minecraft:oak_pla", "minecraft:oak_planks"), ("gamerule minecraft:keep", "minecraft:keep_inventory"), ("damage @s 1 minecraft:lav", "minecraft:lava"), ("dialog show @s minecraft:serv", "minecraft:server_links"),
                ("give @s minecraft:stick[minecraft:custom_na", "minecraft:custom_name="), ("time set ", "minecraft:day"), ("worldborder ", "center"), ("item replace entity @s armor.h", "armor.head"), ("posteffect add @s ", string.Empty),
            })
            {
                using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
                patience.CancelAfter(TimeSpan.FromSeconds(10));
                CompletionResult result = await sweep.Client.Actions.Chat.CompleteAsync("/" + input, input.Length + 1, patience.Token);
                if (expected.Length > 0 && !result.Suggestions.Any(s => s.Text == expected || "minecraft:" + s.Text == expected))
                    incomplete.Add($"/{input} lacks {expected} ({result.Suggestions.Length} suggestions)");

            }

            sweep.Check(incomplete.Count == 0, "completion", () => $"{incomplete.Count}: {string.Join("; ", incomplete)}");
        }, ct);

        await sweep.StepAsync("transfer", async () =>
        {
            ServerTransferRequested? request = null;
            using IDisposable subscription = sweep.Client.Events.Subscribe<ServerTransferRequested>(e => request = e);
            await sweep.Server.SendConsoleAsync($"transfer localhost 25579 {Self}", ct);
            for (int i = 0; i < 50 && request is null; i++)
                await Task.Delay(100, ct);

            sweep.Check(request is { Host: "localhost", Port: 25_579 }, "transfer", () => $"{request}");
            await sweep.ReconnectAsync(ct);
        }, ct);
        sweep.Finish();

        async Task CheckBarAsync(string title, float progress, BossBarColor color, BossBarOverlay overlay)
        {
            BossBar? bar = await sweep.ReadAsync(static s => s.BossBars.Bars.FirstOrDefault(), ct);
            sweep.Check(
                bar is not null && Text(bar.Title) == title && Math.Abs(bar.Progress - progress) < 1e-4 && bar.Color == color && bar.Overlay == overlay,
                "boss bar", () => bar is null ? "no bar" : $"wanted {title} {progress} {color} {overlay}, client {Text(bar.Title)} {bar.Progress} {bar.Color} {bar.Overlay}");
        }

        static int Score(Umpk.Client.ClientState state, string owner) => state.Scoreboard.TryGetScore("obj", owner, out int value) ? value : 0;
    }

    /// <summary>Walks the client's command tree next to the server's command report. The report lists every node with its parser; an operator of level 4 sees all but the commands that only the console may run.</summary>
    private static async Task CompareCommandTreeAsync(ServerContentSweep sweep, CancellationToken ct)
    {
        Umpk.Client.Commands.ServerCommandTree tree = await sweep.ReadAsync(static s => s.ServerCommands.Tree, ct) ?? throw new InvalidOperationException("The client has no command tree.");
        var wrong = new List<string>();
        int nodes = 0;
        foreach (Umpk.Client.Commands.CommandNodeView command in tree.Root.Children)
            if (sweep.Reports.Commands.GetProperty("children").TryGetProperty(command.Name!, out System.Text.Json.JsonElement expected))
                Walk(command, expected, command.Name!);
            else
                wrong.Add($"/{command.Name} is not in the report");

        string[] hidden = [.. sweep.Reports.Commands.GetProperty("children").EnumerateObject().Select(static c => c.Name).Except(tree.Root.Children.Select(static c => c.Name!))];
        sweep.Note($"command nodes compared={nodes}; only for the console: {string.Join(' ', hidden)}");
        sweep.Check(wrong.Count == 0, "command tree", () => $"{wrong.Count}: {string.Join("; ", wrong.Take(20))}");

        void Walk(Umpk.Client.Commands.CommandNodeView node, System.Text.Json.JsonElement expected, string path)
        {
            nodes++;
            string? parser = expected.TryGetProperty("argument", out System.Text.Json.JsonElement p) ? p.GetProperty("type").GetString()
                : expected.TryGetProperty("parser", out p) ? p.GetString() : null;
            if (node.ParserName != parser)
                wrong.Add($"{path}: parser {node.ParserName}, server {parser}");

            if (node.IsExecutable != (expected.TryGetProperty("executable", out System.Text.Json.JsonElement e) && e.GetBoolean()))
                wrong.Add($"{path}: executable {node.IsExecutable}");

            if (!expected.TryGetProperty("children", out System.Text.Json.JsonElement children))
                return;

            // The report names the rule of a disabled experiment too.
            string[] names = [.. children.EnumerateObject().Select(static c => c.Name).Where(static n => !n.EndsWith("max_minecart_speed", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
            string[] actual = [.. node.Children.Select(static c => c.Name!).Order(StringComparer.Ordinal)];
            if (!names.SequenceEqual(actual))
                wrong.Add($"{path}: children [{string.Join(' ', actual.Except(names))}] only on the client, [{string.Join(' ', names.Except(actual))}] only on the server");

            foreach (Umpk.Client.Commands.CommandNodeView child in node.Children)
                if (children.TryGetProperty(child.Name!, out System.Text.Json.JsonElement next))
                    Walk(child, next, path + " " + child.Name);

        }
    }
}
