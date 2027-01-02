using System.Buffers;
using System.Text.Json;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Game.Players;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Support;
using Umpk.TestKit;
using Umpk.Text;
using Xunit;
using PaintingVariantDetails = Umpk.Game.Items.Components.PaintingVariantDetails;

namespace Umpk.Protocol.Java.Tests;

/// <summary>Decodes and re-encodes play packets that the vanilla 26.3, 26.4 and 26.4.1 codecs wrote: the forms that changed in 26.3, and the packets that are modeled from 26.3.</summary>
public sealed class Java26_3PlayPacketNativeTests
{
    private static readonly BlockPos Position = new(10, 64, -20);

    private static readonly Lazy<IReadOnlyList<NativeCase>> Cases = new(ReadCases);

    /// <summary>Packets that changed their form in 26.3 or were modeled before it. Every other packet of the fixture has no codec below 26.3.</summary>
    private static readonly string[] ModeledBefore26Point3 =
    [
        "minecraft:sign_update", "minecraft:open_sign_editor", "minecraft:login", "minecraft:respawn", "minecraft:set_entity_data", "minecraft:animate",
        "minecraft:set_equipment", "minecraft:place_ghost_recipe", "minecraft:update_recipes", "minecraft:set_time", "minecraft:update_advancements",
        "minecraft:game_rule_values", "minecraft:move_vehicle",
    ];

    public static TheoryData<string, int> Rows()
    {
        var rows = new TheoryData<string, int>();
        foreach (string name in Cases.Value.Select(static row => row.Name).Distinct())
            foreach (int protocol in new[] { 777, 778, 779 })
                rows.Add(name, protocol);

        return rows;
    }

    public static TheoryData<string, PacketFlow> NewPackets()
    {
        var rows = new TheoryData<string, PacketFlow>();
        foreach ((string packet, PacketFlow flow) in Cases.Value.Select(static row => (row.Packet, row.Flow)).Distinct())
            if (!ModeledBefore26Point3.Contains(packet))
                rows.Add(packet, flow);

        return rows;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void NativeBodyRoundTripsByteForByte(string name, int protocol)
    {
        NativeCase row = Case(name, protocol);
        object packet = Read(protocol, row);

        byte[] body = Write(protocol, row, packet);

        // Vanilla writes the fields of a text compound in hash order, so only the values can be compared there.
        if (row.Name == "combat-kill")
        {
            Assert.Equal(row.Body.Length, body.Length);
            Assert.Equal(packet, Read(protocol, row with { Body = body }));
            return;
        }

        Assert.Equal(row.Body, body);
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void TruncatedNativeBodyIsRejected(string name, int protocol)
    {
        NativeCase row = Case(name, protocol);
        if (row.Body.Length == 0)
            return;

        // A debug value has no form of its own: it is whatever the frame holds after the subscription id.
        if (row.Packet.StartsWith("minecraft:debug/", StringComparison.Ordinal) && name != "debug-block-cleared")
            return;

        Assert.ThrowsAny<Exception>(() => Read(protocol, row with { Body = row.Body[..^1] }));
    }

    [Theory]
    [MemberData(nameof(NewPackets))]
    public void PacketModeledFrom26Point3StaysUnbound(string identifier, PacketFlow flow)
    {
        Assert.False(BoundCodec.IsImplementedAt(776, ProtocolPhase.Play, flow, identifier));
        Assert.True(BoundCodec.IsImplementedAt(777, ProtocolPhase.Play, flow, identifier));
    }

    [Theory]
    [InlineData("sign-update-back")]
    [InlineData("sign-update-front")]
    [InlineData("login-previous-none")]
    [InlineData("login-previous-survival")]
    [InlineData("respawn-previous-none")]
    [InlineData("respawn-previous-spectator")]
    [InlineData("animate-1")]
    [InlineData("animate-2")]
    public void Protocol776DoesNotWriteTheSameBody(string name)
    {
        NativeCase row = Case(name, 777);
        object packet = Read(777, row);

        byte[]? body = null;
        Exception? error = Record.Exception(() => body = Write(776, row, packet));

        Assert.True(error is not null || !row.Body.AsSpan().SequenceEqual(body), $"{name}: protocol 776 writes the 26.3 body");
    }

    [Theory]
    [InlineData("back", false)]
    [InlineData("front", true)]
    public void SignPacketsNameTheSide(string side, bool front)
    {
        foreach (int protocol in new[] { 777, 778, 779 })
        {
            var update = Decode<ServerboundSignUpdatePacket>("sign-update-" + side, protocol);
            Assert.Equal(Position, update.Pos);
            Assert.Equal(front, update.IsFrontText);
            Assert.Equal(("one", "", "three \u00e9", new string('x', 384)), (update.Line1, update.Line2, update.Line3, update.Line4));

            var open = Decode<ClientboundOpenSignEditorPacket>("open-sign-editor-" + side, protocol);
            Assert.Equal(Position, open.Pos);
            Assert.Equal(front, open.IsFrontText);
        }
    }

    [Fact]
    public void SignUpdateRejectsALineOver384Characters()
    {
        var packet = Decode<ServerboundSignUpdatePacket>("sign-update-front", 777);
        Assert.ThrowsAny<Exception>(() => BoundCodec.At(777, PacketFlow.Serverbound, "minecraft:sign_update").Encode(packet with { Line4 = new string('x', 385) }));
    }

    [Theory]
    [InlineData("none", -1)]
    [InlineData("survival", 0)]
    [InlineData("spectator", 3)]
    public void PreviousGameModeDecodes(string name, int expected)
    {
        foreach (int protocol in new[] { 777, 778, 779 })
            foreach (CommonPlayerSpawnInfo info in new[] { Decode<ClientboundLoginPacket>("login-previous-" + name, protocol).SpawnInfo, Decode<ClientboundRespawnPacket>("respawn-previous-" + name, protocol).SpawnInfo! })
            {
                Assert.Equal(expected, info.PreviousGameType);
                Assert.Equal(0, info.GameType);
                Assert.Equal(protocol == 777 ? 0x0102030405060708L : 0, info.Seed);
                Assert.True(info.IsFlat);
                Assert.Equal(30, info.PortalCooldown);
                Assert.Equal(63, info.SeaLevel);
            }
    }

    [Theory]
    [InlineData("block-empty", null)]
    [InlineData("block-stone", 1)]
    public void OptionalBlockStateIsTheRawStateId(string name, int? expected)
    {
        foreach (int protocol in new[] { 777, 778, 779 })
            Assert.Equal(expected, FirstValue(name, protocol).AsOptionalBlockState());
    }

    /// <summary>Every version with this serializer writes the raw state id with 0 for absent. The body holds entity 5, index 8, serializer 15, the value and the end marker.</summary>
    [Theory]
    [InlineData(762)]
    [InlineData(767)]
    [InlineData(773)]
    [InlineData(776)]
    public void OptionalBlockStateIsTheRawStateIdOnOlderVersions(int protocol)
    {
        BoundPacketCodec codec = BoundCodec.At(protocol, PacketFlow.Clientbound, "minecraft:set_entity_data");
        foreach ((byte wire, int? expected) in new (byte, int?)[] { (0, null), (1, 1) })
        {
            byte[] body = [5, 8, 15, wire, 0xff];
            var packet = Assert.IsType<ClientboundSetEntityDataPacket>(codec.DecodeFrame(body));

            Assert.Equal(expected, Assert.Single(packet.Metadata.Entries).Value.AsOptionalBlockState());
            Assert.Equal(body, codec.Encode(packet));
        }
    }

    [Fact]
    public void PaintingVariantDecodes()
    {
        foreach (int protocol in new[] { 777, 778, 779 })
        {
            Assert.Equal(MetadataValue.VarInt(24), FirstValue("painting-registered", protocol));

            PaintingVariantDetails inline = FirstValue("painting-inline", protocol).AsPaintingVariant();
            Assert.Equal((2, 3, Identifier.Parse("vector:art")), (inline.Width, inline.Height, inline.AssetId));
            Assert.Equal("Title", inline.Title!.ToPlainText());
            Assert.Null(inline.Author);
        }
    }

    [Fact]
    public void ResolvableProfileDecodes()
    {
        foreach (int protocol in new[] { 777, 778, 779 })
        {
            ResolvableProfile resolved = FirstValue("profile-resolved", protocol).AsResolvableProfile();
            Assert.True(resolved.IsResolved);
            Assert.Equal("Vector", resolved.Name);
            Assert.Equal(new Guid("01234567-89ab-cdef-8edc-ba9876543210"), resolved.Id);
            Assert.Equal(new (string, string, string?)[] { ("textures", "dmFsdWU=", "c2ln"), ("plain", "v", null) }, resolved.Properties.Select(static property => (property.Name, property.Value, property.Signature)));

            ResolvableProfile named = FirstValue("profile-name", protocol).AsResolvableProfile();
            Assert.Equal((false, "Vector", (Guid?)null), (named.IsResolved, named.Name, named.Id));
            Assert.Equal(new Guid("00000000-0000-0001-0000-000000000002"), FirstValue("profile-uuid", protocol).AsResolvableProfile().Id);
        }
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 4)]
    [InlineData(2, 5)]
    public void AnimationKeepsItsPublicNumber(int wire, byte action)
    {
        foreach (int protocol in new[] { 777, 778, 779 })
            Assert.Equal(new ClientboundAnimatePacket(321, action), Decode<ClientboundAnimatePacket>($"animate-{wire}", protocol));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void AnimationWithoutA26Point3NumberIsNotWritten(byte action)
    {
        Assert.ThrowsAny<Exception>(() => BoundCodec.At(777, PacketFlow.Clientbound, "minecraft:animate").Encode(new ClientboundAnimatePacket(321, action)));
    }

    [Fact]
    public void PlayerAndVehiclePacketsDecode()
    {
        foreach (int protocol in new[] { 777, 778, 779 })
        {
            Assert.Equal(new ClientboundMoveVehiclePacket(1.5, 64, -2.25, 90f, -30f), Decode<ClientboundMoveVehiclePacket>("move-vehicle-clientbound", protocol));
            Assert.Equal(new ClientboundPlayerLookAtPacket(LookAnchor.Eyes, new Vec3d(1.5, 64, -2.25), null, LookAnchor.Feet), Decode<ClientboundPlayerLookAtPacket>("look-at-point", protocol));
            Assert.Equal(new ClientboundPlayerLookAtPacket(LookAnchor.Feet, new Vec3d(1.5, 64, -2.25), 321, LookAnchor.Eyes), Decode<ClientboundPlayerLookAtPacket>("look-at-entity", protocol));
            Assert.Equal(new ClientboundPlayerRotationPacket(15f, true, -5f, false), Decode<ClientboundPlayerRotationPacket>("rotation-relative", protocol));
            Assert.Equal(300, Decode<ClientboundPlayerCombatEndPacket>("combat-end", protocol).Duration);
            var kill = Decode<ClientboundPlayerCombatKillPacket>("combat-kill", protocol);
            Assert.Equal(77, kill.PlayerId);
            var content = Assert.IsType<TranslatableContent>(kill.Message.Content);
            Assert.Equal("death.attack.fall", content.Key);
            Assert.Single(content.Args);
            Assert.Equal(new ClientboundProjectilePowerPacket(321, 0.1), Decode<ClientboundProjectilePowerPacket>("projectile-power", protocol));
            Assert.Equal(new ClientboundMountScreenOpenPacket(3, 5, 321), Decode<ClientboundMountScreenOpenPacket>("mount-screen", protocol));

            var track = Decode<ClientboundMoveMinecartAlongTrackPacket>("minecart-track", protocol);
            Assert.Equal(new MinecartStep(new Vec3d(1.5, 64, -2.25), new Vec3d(0.25, 0, -0.5), 90f, -45f, 0.5f), track.Steps[0]);
            Assert.Equal(2, track.Steps.Count);
        }
    }

    [Fact]
    public void ServerInformationPacketsDecode()
    {
        foreach (int protocol in new[] { 777, 778, 779 })
        {
            int sword = protocol == 777 ? 1050 : 1073;
            Assert.Equal([new StatisticValue(8, 23, 300), new StatisticValue(0, 1, 5), new StatisticValue(2, sword, 1)], Decode<ClientboundAwardStatsPacket>("award-stats", protocol).Values);

            var query = Decode<ClientboundTagQueryPacket>("tag-query", protocol);
            Assert.Equal(9, query.TransactionId);
            Assert.Equal("minecraft:cow", query.Tag!.GetString("id"));
            Assert.Null(Decode<ClientboundTagQueryPacket>("tag-query-empty", protocol).Tag);

            Assert.Equal(
                [new(Identifier.Parse("minecraft:keep_inventory"), "true"), new(Identifier.Parse("minecraft:random_tick_speed"), "3")],
                Decode<ClientboundGameRuleValuesPacket>("game-rules", protocol).Values);

            var time = Decode<ClientboundSetTimePacket>("set-time", protocol);
            Assert.Equal(123456, time.GameTime);
            Assert.Equal([new WorldClockUpdate(0, 6000, 0.5f, 1f), new WorldClockUpdate(1, 100, 0f, 0f)], time.Clocks!);
            Assert.Empty(Decode<ClientboundSetTimePacket>("set-time-only", protocol).Clocks!);
        }
    }

    /// <summary>The game rule values have the same packet class from 26.1 to 26.4.1, and no codec before it.</summary>
    [Fact]
    public void GameRuleValuesStartAt775()
    {
        NativeCase row = Case("game-rules", 777);
        Assert.False(BoundCodec.IsImplementedAt(774, ProtocolPhase.Play, row.Flow, row.Packet));
        foreach (int protocol in new[] { 775, 776 })
        {
            var packet = Assert.IsType<ClientboundGameRuleValuesPacket>(Read(protocol, row));
            Assert.Equal(Decode<ClientboundGameRuleValuesPacket>("game-rules", 777).Values, packet.Values);
            Assert.Equal(row.Body, Write(protocol, row, packet));
        }
    }

    [Fact]
    public void TestAndDebugPacketsDecode()
    {
        foreach (int protocol in new[] { 777, 778, 779 })
        {
            var status = Decode<ClientboundTestInstanceBlockStatusPacket>("test-status", protocol);
            Assert.Equal(("ok", new BlockPos(1, 2, 300)), (status.Status.ToPlainText(), status.Size!.Value));
            Assert.Null(Decode<ClientboundTestInstanceBlockStatusPacket>("test-status-no-size", protocol).Size);
            Assert.Equal(new ClientboundGameTestHighlightPosPacket(Position, new BlockPos(1, 2, 3)), Decode<ClientboundGameTestHighlightPosPacket>("test-highlight", protocol));
            Assert.Equal([1L, 2, -3, 4], Decode<ClientboundDebugSamplePacket>("debug-sample", protocol).Sample);

            var block = Decode<ClientboundDebugBlockValuePacket>("debug-block", protocol);
            Assert.Equal((Position, 14, 8), (block.Position, block.SubscriptionId, block.Value!.Length));
            Assert.Null(Decode<ClientboundDebugBlockValuePacket>("debug-block-cleared", protocol).Value);
            Assert.Equal((new ChunkPos(3, -4), 11), Decode<ClientboundDebugChunkValuePacket>("debug-chunk", protocol) is var chunk ? (chunk.Position, chunk.SubscriptionId) : default);
            Assert.Equal((321, 14), Decode<ClientboundDebugEntityValuePacket>("debug-entity", protocol) is var entity ? (entity.EntityId, entity.SubscriptionId) : default);
            Assert.Equal((14, 8), Decode<ClientboundDebugEventPacket>("debug-event", protocol) is var debug ? (debug.SubscriptionId, debug.Value.Length) : default);
        }
    }

    [Fact]
    public void EquipmentDecodes()
    {
        foreach (int protocol in new[] { 777, 778, 779 })
        {
            var packet = Decode<ClientboundSetEquipmentPacket>("equipment", protocol);
            Assert.Equal(321, packet.EntityId);
            Assert.Equal([EquipmentSlot.MainHand, EquipmentSlot.Head, EquipmentSlot.Body, EquipmentSlot.Saddle], packet.Slots!.Select(static slot => slot.Slot));
            AssertSword(packet.Slots![0].Item, protocol);
            Assert.True(packet.Slots[1].Item.IsEmpty);
            Assert.Equal(3, packet.Slots[2].Item.Count);

            // A caller that fills only the raw list writes the same body.
            NativeCase row = Case("equipment", protocol);
            Assert.Equal(row.Body, Write(protocol, row, packet with { Slots = null }));
        }
    }

    [Fact]
    public void RecipePacketsDecode()
    {
        foreach (int protocol in new[] { 777, 778, 779 })
        {
            int sword = protocol == 777 ? 1050 : 1073;
            var ghost = Decode<ClientboundPlaceGhostRecipePacket>("ghost-recipe", protocol);
            Assert.Equal(3, ghost.ContainerId);
            var shapeless = Assert.IsType<RecipeDisplay.CraftingShapeless>(ghost.Display);
            AssertSword(Assert.IsType<SlotDisplay.Stack>(shapeless.Result).Value, protocol);

            var recipes = Decode<ClientboundUpdateRecipesPacket>("update-recipes", protocol);
            RecipePropertySet set = Assert.Single(recipes.ItemSets!);
            Assert.Equal(Identifier.Parse("minecraft:furnace_input"), set.Property);
            Assert.Equal([1], set.ItemIds);
            StonecutterRecipe cut = Assert.Single(recipes.StonecutterRecipes!);
            Assert.Equal([1, sword], Assert.IsType<RecipeIngredient.Items>(cut.Input).ItemIds);
            AssertSword(Assert.IsType<SlotDisplay.Stack>(cut.Option).Value, protocol);
        }
    }

    [Fact]
    public void AdvancementsDecode()
    {
        foreach (int protocol in new[] { 777, 778, 779 })
        {
            var packet = Decode<ClientboundUpdateAdvancementsPacket>("advancements", protocol);
            Assert.True(packet.Reset);
            Assert.True(packet.ShowAdvancements);
            Assert.Equal(["vector:root", "vector:child", "vector:plain"], packet.Added.Select(static entry => entry.Id.ToString()));
            Assert.Equal(["vector:old", "vector:older"], packet.Removed.Select(static id => id.ToString()));

            AdvancementEntry root = packet.Added[0];
            Assert.Equal((0f, 1.5f), (root.PositionX, root.PositionY));
            Assert.Null(root.Value.Parent);
            AdvancementDisplayInfo shown = root.Value.Display!;
            Assert.Equal("Root", shown.Title.ToPlainText());
            AssertSword(shown.Icon, protocol);
            Assert.Equal((AdvancementFrameType.Task, true, false), (shown.Frame, shown.ShowToast, shown.Hidden));
            Assert.Equal("minecraft:gui/advancements/backgrounds/stone", shown.Background.ToString());

            AdvancementEntry child = packet.Added[1];
            Assert.Equal((1f, -2f), (child.PositionX, child.PositionY));
            Assert.Equal("vector:root", child.Value.Parent.ToString());
            Assert.Equal((AdvancementFrameType.Challenge, false, true), (child.Value.Display!.Frame, child.Value.Display.ShowToast, child.Value.Display.Hidden));
            Assert.Null(child.Value.Display.Background);
            Assert.Equal([["a", "b"], ["c"]], child.Value.Requirements);
            Assert.True(child.Value.SendsTelemetryEvent);
            Assert.Null(packet.Added[2].Value.Display);

            Dictionary<string, long?> dates = packet.Progress.SelectMany(static entry => entry.Criteria.Select(criterion => ($"{entry.Id}/{criterion.CriterionId}", criterion.ObtainedEpochMillis))).ToDictionary();
            Assert.Equal(1700000000123L, dates["vector:root/only"]);
            Assert.Equal(1700000001000L, dates["vector:child/a"]);
            Assert.Null(dates["vector:child/b"]);
            Assert.Null(dates["vector:child/c"]);

            var progress = Decode<ClientboundUpdateAdvancementsPacket>("advancements-progress-only", protocol);
            Assert.False(progress.Reset);
            Assert.False(progress.ShowAdvancements);
            Assert.Empty(progress.Added);
            Assert.All(Assert.Single(progress.Progress).Criteria, static criterion => Assert.Null(criterion.ObtainedEpochMillis));
        }
    }

    [Fact]
    public void ServerboundPacketsDecode()
    {
        foreach (int protocol in new[] { 777, 778, 779 })
        {
            Assert.Equal(new ServerboundSpectatorActionPacket(321), Decode<ServerboundSpectatorActionPacket>("spectate", protocol));
            Assert.Equal(new ServerboundSpectatorActionPacket(null), Decode<ServerboundSpectatorActionPacket>("spectate-none", protocol));
            Assert.Equal(new ServerboundEntityTagQueryPacket(9, 321), Decode<ServerboundEntityTagQueryPacket>("entity-tag-query", protocol));
            Assert.Equal(new ServerboundBlockEntityTagQueryPacket(9, Position), Decode<ServerboundBlockEntityTagQueryPacket>("block-tag-query", protocol));
            Assert.Equal(new ServerboundSetCommandMinecartPacket(321, "say hi", true), Decode<ServerboundSetCommandMinecartPacket>("command-minecart", protocol));
            Assert.Equal(new ServerboundChangeDifficultyPacket(3), Decode<ServerboundChangeDifficultyPacket>("difficulty", protocol));
            Assert.Equal(new ServerboundLockDifficultyPacket(true), Decode<ServerboundLockDifficultyPacket>("difficulty-lock", protocol));
            Assert.Equal(new ServerboundChangeGameModePacket(GameMode.Spectator), Decode<ServerboundChangeGameModePacket>("game-mode", protocol));
            Assert.Equal(new ServerboundBundleItemSelectedPacket(36, 2), Decode<ServerboundBundleItemSelectedPacket>("bundle-select", protocol));
            Assert.Equal(new ServerboundBundleItemSelectedPacket(36, -1), Decode<ServerboundBundleItemSelectedPacket>("bundle-clear", protocol));
            Assert.Equal(new ServerboundSetBeaconPacket(0, 9), Decode<ServerboundSetBeaconPacket>("beacon", protocol));
            Assert.Equal(new ServerboundSetBeaconPacket(null, null), Decode<ServerboundSetBeaconPacket>("beacon-empty", protocol));
            Assert.Equal([1, 11], Decode<ServerboundDebugSubscriptionRequestPacket>("debug-request", protocol).SubscriptionIds.Order());
        }
    }

    [Fact]
    public void ServerboundBlockEditPacketsDecode()
    {
        foreach (int protocol in new[] { 777, 778, 779 })
        {
            Assert.Equal(new ServerboundJigsawGeneratePacket(Position, 7, true), Decode<ServerboundJigsawGeneratePacket>("jigsaw-generate", protocol));
            Assert.Equal(
                new ServerboundSetJigsawBlockPacket(Position, Identifier.Parse("vector:name"), Identifier.Parse("vector:target"), Identifier.Parse("minecraft:empty"), "minecraft:air", "aligned", 4, -5),
                Decode<ServerboundSetJigsawBlockPacket>("jigsaw-set", protocol));

            var structure = Decode<ServerboundSetStructureBlockPacket>("structure-set", protocol);
            Assert.Equal((Position, 1, 1, "vector:house"), (structure.Position, structure.Action, structure.Mode, structure.Name));
            Assert.Equal((new BlockPos(1, -2, 3), new BlockPos(4, 5, 6), 2, 2, "meta"), (structure.Offset, structure.Size, structure.Mirror, structure.Rotation, structure.Data));
            Assert.Equal((true, true, false, false, 0.5f, 123456789L), (structure.IgnoreEntities, structure.ShowAir, structure.ShowBoundingBox, structure.Strict, structure.Integrity, structure.Seed));

            Assert.Equal(new ServerboundSetTestBlockPacket(Position, 2, "message"), Decode<ServerboundSetTestBlockPacket>("test-block-set", protocol));
            var test = Decode<ServerboundTestInstanceBlockActionPacket>("test-action", protocol);
            Assert.Equal((Position, 6, Identifier.Parse("vector:test"), new BlockPos(4, 5, 6)), (test.Position, test.Action, test.Test!.Value, test.Size));
            Assert.Equal((1, true, "oops"), (test.Rotation, test.IgnoreEntities, test.ErrorMessage!.ToPlainText()));
        }
    }

    [Fact]
    public void BundleSelectionBelowMinusOneIsRejected()
    {
        // Slot 36 and the index -2 as a five-byte VarInt, which the vanilla decoder refuses.
        Assert.ThrowsAny<Exception>(() => BoundCodec.At(777, PacketFlow.Serverbound, "minecraft:bundle_item_selected").DecodeFrame(Convert.FromHexString("24feffffff0f")));
    }

    private static void AssertSword(ItemStack item, int protocol)
    {
        Assert.Equal(protocol == 777 ? 1050 : 1073, item.Item.NetworkId);
        Assert.Equal(7, item.Damage);
        Assert.Equal("Vector", item.CustomName!.ToPlainText());
    }

    /// <summary>The first value of a two-value list, after a check that the value behind it was read too.</summary>
    private static MetadataValue FirstValue(string name, int protocol)
    {
        EntityMetadataList metadata = Decode<ClientboundSetEntityDataPacket>("entity-data-" + name, protocol).Metadata;
        Assert.Empty(metadata.RawTail);
        Assert.Equal(2, metadata.Entries.Count);
        Assert.Equal(20, metadata.Entries[1].Index);
        Assert.Equal(MetadataValue.Byte(0x5a), metadata.Entries[1].Value);
        return metadata.Entries[0].Value;
    }

    private static T Decode<T>(string name, int protocol)
        where T : IPacket
    {
        return Assert.IsType<T>(Read(protocol, Case(name, protocol)));
    }

    private static object Read(int protocol, NativeCase row) =>
        BoundCodec.At(protocol, row.Flow, row.Packet).Decode(row.Body, Context(protocol));

    private static byte[] Write(int protocol, NativeCase row, object packet)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        BoundCodec.At(protocol, row.Flow, row.Packet).Encode(ref writer, packet, Context(protocol));
        return buffer.WrittenSpan.ToArray();
    }

    private static PacketCodecContext Context(int protocol) => new(JavaGameData.Registries(protocol), IConnectionCodecState.Empty);

    private static NativeCase Case(string name, int protocol) =>
        Cases.Value.Single(row => row.Name == name && (row.Protocol is null || row.Protocol == Math.Min(protocol, 778)));

    private static IReadOnlyList<NativeCase> ReadCases()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(FixturePaths.RepoRoot(), "tests", "Umpk.Protocol.Java.Tests", "Fixtures", "Java26_3PlayPackets.native.json")));
        return [.. document.RootElement.GetProperty("cases").EnumerateArray().Select(static row => new NativeCase(
            row.GetProperty("name").GetString()!,
            Enum.Parse<PacketFlow>(row.GetProperty("flow").GetString()!, ignoreCase: true),
            row.GetProperty("packet").GetString()!,
            Convert.FromHexString(row.GetProperty("body_hex").GetString()!),
            row.TryGetProperty("protocol", out JsonElement protocol) ? protocol.GetInt32() : null))];
    }

    private sealed record NativeCase(string Name, PacketFlow Flow, string Packet, byte[] Body, int? Protocol);
}
