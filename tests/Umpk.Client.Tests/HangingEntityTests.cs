using Umpk.Client.Events;
using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Items.Components;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>Item frames, paintings and leash knots travel as the block that they hang in. The client computes the position from that block, the direction and, for a painting, the size of its variant.</summary>
public sealed class HangingEntityTests
{
    private const int Id = 42;
    private static readonly BlockPos Anchor = new(-17, 70, 2);
    private static readonly Guid Uuid = new("01234567-89ab-cdef-8edc-c69a76543210");

    // Through 1.12.2 the direction is a horizontal index (south, west, north, east); from 1.13 it is the block face.
    [Theory]
    [InlineData(47, "item_frame", 0, .5, .5, .03125)]
    [InlineData(47, "item_frame", 1, .96875, .5, .5)]
    [InlineData(340, "item_frame", 2, .5, .5, .96875)]
    [InlineData(340, "item_frame", 3, .03125, .5, .5)]
    [InlineData(404, "item_frame", 5, .03125, .5, .5)]
    [InlineData(404, "item_frame", 1, .5, .03125, .5)]
    [InlineData(754, "item_frame", 2, .5, .5, .96875)]
    [InlineData(755, "glow_item_frame", 4, .96875, .5, .5)]
    [InlineData(774, "item_frame", 3, .5, .5, .03125)]
    [InlineData(779, "item_frame", 0, .5, .96875, .5)]
    [InlineData(47, "leash_knot", 0, .5, .5, .5)]
    [InlineData(340, "leash_knot", 0, .5, .5, .5)]
    [InlineData(754, "leash_knot", 0, .5, .5, .5)]
    [InlineData(755, "leash_knot", 0, .5, .375, .5)]
    [InlineData(779, "leash_knot", 0, .5, .375, .5)]
    public async Task ASpawnReportsTheVanillaPosition(int protocol, string type, int data, double x, double y, double z)
    {
        ApplierHarness harness = Harness(protocol);

        Entity entity = await SpawnAsync(harness, type, data);

        Assert.Equal(Offset(x, y, z), entity.Position);
        Assert.Equal(new Vec3d(Anchor.X, Anchor.Y, Anchor.Z), harness.State.PacketBases.Get(entity));
    }

    // An even width moves the centre half a block to the left of the painting's face, and an even height half a block up.
    [Theory]
    [InlineData(47, "Kebab", null, 0, .5, .5, .03125)]
    [InlineData(47, "Pool", null, 0, 1, .5, .03125)]
    [InlineData(340, "SkullAndRoses", null, 2, 0, 1, .96875)]
    [InlineData(340, "BurningSkull", null, 1, .96875, 1, 1)]
    [InlineData(404, "", 13, 1, .96875, 1, .5)]
    [InlineData(754, "", 25, 3, .03125, .5, 0)]
    [InlineData(758, "", 4, 3, .03125, .5, .5)]
    public async Task ThePaintingPacketCarriesTheVariant(int protocol, string title, int? motive, byte facing, double x, double y, double z)
    {
        ApplierHarness harness = Harness(protocol);

        await harness.ApplyAsync(new ClientboundAddPaintingPacket(Id, title, Anchor, facing, protocol == 47 ? null : Uuid, motive));

        Entity painting = harness.State.Entities.Get(Id)!;
        Assert.Equal(Offset(x, y, z), painting.Position);
        Assert.Equal(facing >= 2 ? facing * 90 - 360 : facing * 90, painting.Yaw);
        Assert.Equal(protocol == 47 ? Guid.Empty : Uuid, painting.Uuid);
    }

    /// <summary>From 1.19 a painting spawns as any other entity, and its variant follows in the metadata. 29 is the largest one, four blocks by three.</summary>
    [Theory]
    [InlineData(759)]
    [InlineData(762)]
    [InlineData(766)]
    public async Task ThePaintingVariantFollowsInTheMetadata(int protocol)
    {
        ApplierHarness harness = Harness(protocol);
        Entity painting = await SpawnAsync(harness, "painting", 3);
        Assert.Equal(Offset(.5, .5, .03125), painting.Position);
        var moved = new List<int>();
        using IDisposable subscription = harness.Events.Subscribe<EntityMoved>(move => moved.Add(move.EntityId));

        // The air supply is a number too and says nothing about the variant.
        await harness.ApplyAsync(Metadata(new EntityDataEntry(1, MetadataValue.VarInt(29))));
        Assert.Equal(Offset(.5, .5, .03125), painting.Position);
        Assert.Empty(moved);

        await harness.ApplyAsync(Metadata(new EntityDataEntry(8, MetadataValue.VarInt(29))));
        Assert.Equal(Offset(1, .5, .03125), painting.Position);
        Assert.Equal([Id], moved);
    }

    /// <summary>From 1.21 the server sends the variants, and leaves out the contents of those that the client knows from the vanilla pack.</summary>
    [Theory]
    [InlineData(767)]
    [InlineData(774)]
    [InlineData(779)]
    public async Task TheServerNamesThePaintingVariants(int protocol)
    {
        ApplierHarness harness = Harness(protocol);
        await harness.ApplyAsync(new ClientboundConfigRegistryDataPacket(Identifier.Minecraft("painting_variant"),
        [
            new(Identifier.Parse("vector:square"), new NbtCompound { ["width"] = new NbtInt(2), ["height"] = new NbtInt(4) }),
            new(Identifier.Minecraft("backyard"), null),
            new(Identifier.Minecraft("fighters"), null),
        ]));
        Entity painting = await SpawnAsync(harness, "painting", 2);
        Assert.Equal(Offset(0, 1, .96875), painting.Position);

        await harness.ApplyAsync(Metadata(new EntityDataEntry(8, MetadataValue.VarInt(1))));
        Assert.Equal(Offset(.5, 1, .96875), painting.Position);

        await harness.ApplyAsync(Metadata(new EntityDataEntry(8, MetadataValue.VarInt(2))));
        Assert.Equal(Offset(0, 1, .96875), painting.Position);

        await harness.ApplyAsync(Metadata(new EntityDataEntry(8, MetadataValue.PaintingVariant(new PaintingVariantDetails(3, 1, Identifier.Parse("vector:art"), null, null)))));
        Assert.Equal(Offset(.5, .5, .96875), painting.Position);
    }

    [Theory]
    [InlineData(774)]
    [InlineData(779)]
    public async Task ANewDirectionTurnsTheFrame(int protocol)
    {
        ApplierHarness harness = Harness(protocol);
        Entity frame = await SpawnAsync(harness, "item_frame", 3);

        await harness.ApplyAsync(Metadata(new EntityDataEntry(8, MetadataValue.Direction(Direction.West))));
        Assert.Equal(Offset(.96875, .5, .5), frame.Position);
        Assert.Equal((90f, 0f), (frame.Yaw, frame.Pitch));

        await harness.ApplyAsync(Metadata(new EntityDataEntry(8, MetadataValue.Direction(Direction.Up))));
        Assert.Equal(Offset(.5, .03125, .5), frame.Position);
        Assert.Equal((0f, -90f), (frame.Yaw, frame.Pitch));
    }

    [Theory]
    [InlineData(47)]
    [InlineData(340)]
    [InlineData(754)]
    [InlineData(779)]
    public async Task AMoveChangesTheBlockAndKeepsTheOffset(int protocol)
    {
        ApplierHarness harness = Harness(protocol);
        Entity knot = await SpawnAsync(harness, "leash_knot", 0);
        double height = protocol < 755 ? .5 : .375;

        await harness.ApplyAsync(new ClientboundMoveEntityPosPacket(Id, protocol == 47 ? (short)32 : (short)4096, 0, 0, false));
        Assert.Equal(new Vec3d(Anchor.X + 1.5, Anchor.Y + height, Anchor.Z + .5), knot.Position);

        var target = new Vec3d(5, 71, -4);
        await harness.ApplyAsync(protocol < 768
            ? new ClientboundTeleportEntityPacket(Id, target.X, target.Y, target.Z, 0, 0, false, null, 0)
            : new ClientboundEntityPositionSyncPacket(Id, new PositionMoveRotation(target, Vec3d.Zero, 0, 0), false));
        Assert.Equal(new Vec3d(5.5, 71 + height, -3.5), knot.Position);
        Assert.Equal(target, harness.State.PacketBases.Get(knot));
    }

    /// <summary>The box of a knot is the same on every version, although the position inside it moved in 1.17.</summary>
    [Theory]
    [InlineData(754)]
    [InlineData(755)]
    public async Task TheBodyOfAKnotStaysOnTheFence(int protocol)
    {
        ApplierHarness harness = Harness(protocol);
        Entity knot = await SpawnAsync(harness, "leash_knot", 0);

        Aabb body = VanillaEntityBodyEstimate.Body(knot);

        Assert.Equal((Anchor.Y + .375, Anchor.Y + .875), (body.MinY, body.MaxY));
        // The packet base is the corner of the block, and no part of the knot is there.
        Assert.False(harness.State.CanUnresolvedEntityReach(knot, new Aabb(Anchor.X, Anchor.Y, Anchor.Z, Anchor.X + .2, Anchor.Y + .3, Anchor.Z + .2)));
    }

    private static Vec3d Offset(double x, double y, double z) => new(Anchor.X + x, Anchor.Y + y, Anchor.Z + z);

    private static ClientboundSetEntityDataPacket Metadata(EntityDataEntry entry) => new(Id, new EntityMetadataList([entry], []));

    private static ApplierHarness Harness(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        var harness = new ApplierHarness(version!);
        harness.State.Registries = JavaGameData.Registries(protocol);
        return harness;
    }

    private static async Task<Entity> SpawnAsync(ApplierHarness harness, string type, int data)
    {
        RegistryAccess registries = harness.State.Registries!;
        int typeId = (registries.LegacyObjectTypes ?? registries.EntityTypes)[Identifier.Minecraft(type)].NetworkId;
        await harness.ApplyAsync(new ClientboundAddEntityPacket(Id, Uuid, typeId, Anchor.X, Anchor.Y, Anchor.Z, 0, 0, 0, data, 0, 0, 0, null));
        Entity entity = harness.State.Entities.Get(Id)!;
        Assert.Equal(type, entity.Type.Id.Path);
        return entity;
    }
}
