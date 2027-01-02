using System.Runtime.CompilerServices;
using Umpk.Game.Entities;
using Umpk.Game.Items.Components;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Internal;

/// <summary>The position of item frames, paintings and leash knots. Every position on the wire is the block that such an entity hangs in, and the client computes the entity's position from that block, the direction it faces and, for a painting, the size of its variant.</summary>
internal sealed class HangingEntityState
{
    /// <summary>Half a block, less half the sixteenth of a block that the entity is thick.</summary>
    private const double WallDistance = 0.46875;

    /// <summary>The first metadata index behind the fields that every entity has, from 1.17 on.</summary>
    private const int FirstOwnMetadataIndex = 8;

    private static readonly Identifier VariantRegistry = Identifier.Minecraft("painting_variant");

    /// <summary>The vanilla paintings with their size in blocks. The first thirty stand in the order of the 1.19 to 1.20.6 registry; 1.13 to 1.18.2 have the same order without the four elements.</summary>
    private static readonly (string Name, PaintingSize Size)[] VanillaPaintings =
    [
        ("kebab", new(1, 1)), ("aztec", new(1, 1)), ("alban", new(1, 1)), ("aztec2", new(1, 1)), ("bomb", new(1, 1)), ("plant", new(1, 1)), ("wasteland", new(1, 1)),
        ("pool", new(2, 1)), ("courbet", new(2, 1)), ("sea", new(2, 1)), ("sunset", new(2, 1)), ("creebet", new(2, 1)),
        ("wanderer", new(1, 2)), ("graham", new(1, 2)),
        ("match", new(2, 2)), ("bust", new(2, 2)), ("stage", new(2, 2)), ("void", new(2, 2)), ("skull_and_roses", new(2, 2)), ("wither", new(2, 2)),
        ("fighters", new(4, 2)), ("pointer", new(4, 4)), ("pigscene", new(4, 4)), ("burning_skull", new(4, 4)), ("skeleton", new(4, 3)),
        ("earth", new(2, 2)), ("wind", new(2, 2)), ("water", new(2, 2)), ("fire", new(2, 2)), ("donkey_kong", new(4, 3)),
        ("baroque", new(2, 2)), ("humble", new(2, 2)), ("meditative", new(1, 1)), ("prairie_ride", new(1, 2)), ("unpacked", new(4, 4)),
        ("backyard", new(3, 4)), ("bouquet", new(3, 3)), ("cavebird", new(3, 3)), ("changing", new(4, 2)), ("cotan", new(3, 3)), ("endboss", new(3, 3)),
        ("fern", new(3, 3)), ("finding", new(4, 2)), ("lowmist", new(4, 2)), ("orb", new(4, 4)), ("owlemons", new(3, 3)), ("passage", new(4, 2)),
        ("pond", new(3, 4)), ("sunflowers", new(3, 3)), ("tides", new(3, 3)), ("dennis", new(3, 3)),
    ];

    private const int FirstElement = 25, ElementCount = 4, StaticVariantCount = 30;

    private readonly ConditionalWeakTable<Entity, Hanging> _entities = new();

    private PaintingSize[]? _serverVariants;

    /// <summary>Records the painting variants of a 1.21+ server. Other registries have no effect.</summary>
    public void RecordContents(ClientboundConfigRegistryDataPacket registry)
    {
        if (registry.Registry == VariantRegistry)
            _serverVariants = [.. registry.Entries.Select(static entry => entry.Data is NbtCompound variant
                ? new PaintingSize(variant.GetInt("width"), variant.GetInt("height"))
                : entry.Id.IsMinecraft ? SizeOf(entry.Id.Path) : PaintingSize.Smallest)];
    }

    /// <summary>Takes a new entity whose position is still the one of its spawn packet, and moves it to its place. Entities that do not hang are left alone.</summary>
    /// <param name="entity">The new entity.</param>
    /// <param name="protocol">The protocol version.</param>
    /// <param name="objectData">The data number of an <c>add_entity</c> packet, which is the direction of a frame or painting.</param>
    /// <param name="painting">The packet of a painting that spawned through <c>add_painting</c>.</param>
    public void Register(Entity entity, int protocol, int objectData, ClientboundAddPaintingPacket? painting)
    {
        if (painting is not null)
            _entities.Add(entity, new Hanging { Direction = Horizontal(painting.Facing), Size = SizeOf(painting) });
        else if (!entity.Type.Id.IsMinecraft)
            return;
        else if (entity.Type.Id.Path == "leash_knot")
            _entities.Add(entity, new Hanging { KnotHeight = protocol >= FirstLowKnotProtocol ? 0.375 : 0.5 });
        else if (entity.Type.Id.Path is "item_frame" or "glow_item_frame")
            _entities.Add(entity, new Hanging { Direction = protocol >= FirstBlockFaceProtocol ? (Direction)Math.Abs(objectData % 6) : Horizontal(objectData) });
        else if (entity.Type.Id.Path == "painting")
            _entities.Add(entity, new Hanging { Direction = (Direction)Math.Abs(objectData % 6), Size = VariantSize(0) });
        else
            return;

        entity.Position = Place(entity, entity.Position);
    }

    /// <summary>The position of an entity that the server puts at a wire position. It is the same position for an entity that does not hang.</summary>
    public Vec3d Place(Entity entity, Vec3d wirePosition)
    {
        if (!_entities.TryGetValue(entity, out Hanging? hanging))
            return wirePosition;

        hanging.Block = BlockPos.Containing(wirePosition);
        return hanging.Position;
    }

    /// <summary>The position that an entity would have at a wire position, without moving it there.</summary>
    public Vec3d Preview(Entity entity, Vec3d wirePosition) =>
        _entities.TryGetValue(entity, out Hanging? hanging) ? hanging.At(BlockPos.Containing(wirePosition)) : wirePosition;

    /// <summary>Applies a new direction or painting variant, and reports whether the entity moved.</summary>
    public bool ObserveMetadata(Entity entity, EntityDataEntry entry)
    {
        if (entry.Index < FirstOwnMetadataIndex || !_entities.TryGetValue(entity, out Hanging? hanging) || hanging.KnotHeight is not null)
            return false;

        bool painting = entity.Type.Id.Path == "painting";
        if (entry.Value.Kind == MetadataValueKind.Direction)
        {
            hanging.Direction = entry.Value.AsDirection();
            entity.Yaw = Yaw(hanging.Direction);
            entity.Pitch = -90 * hanging.Direction.StepY();
        }
        else if (painting && entry.Value.Kind == MetadataValueKind.VarInt)
            hanging.Size = VariantSize(entry.Value.AsVarInt());
        else if (painting && entry.Value.Kind == MetadataValueKind.PaintingVariant)
        {
            PaintingVariantDetails variant = entry.Value.AsPaintingVariant();
            hanging.Size = new PaintingSize(variant.Width, variant.Height);
        }
        else
            return false;

        Vec3d previous = entity.Position;
        entity.Position = hanging.Position;
        return entity.Position != previous;
    }

    /// <summary>The yaw of a horizontal direction, from -180 up to 180 as packet angles are read, and 0 for up and down.</summary>
    public static float Yaw(Direction direction) => direction switch
    {
        Direction.West => 90,
        Direction.North => -180,
        Direction.East => -90,
        _ => 0,
    };

    /// <summary>The direction of a horizontal index: south, west, north, east.</summary>
    public static Direction Horizontal(int index) => Math.Abs(index % 4) switch
    {
        0 => Direction.South,
        1 => Direction.West,
        2 => Direction.North,
        _ => Direction.East,
    };

    public void Remove(Entity entity) => _entities.Remove(entity);

    /// <summary>Forgets the entities. The variants stay, because a configuration re-entry does not have to send them again.</summary>
    public void Clear() => _entities.Clear();

    /// <summary>Forgets the variants of the last connection.</summary>
    public void ClearVariants() => _serverVariants = null;

    private const int FirstBlockFaceProtocol = 393;

    private const int FirstLowKnotProtocol = 755;

    private PaintingSize VariantSize(int id) => _serverVariants is { } sent
        ? (uint)id < (uint)sent.Length ? sent[id] : PaintingSize.Smallest
        : (uint)id < StaticVariantCount ? VanillaPaintings[id].Size : PaintingSize.Smallest;

    // The 1.8 to 1.12.2 names have capitals and no underscores, such as SkullAndRoses.
    private static PaintingSize SizeOf(ClientboundAddPaintingPacket painting) => painting.MotiveId is { } id
        ? (uint)(id < FirstElement ? id : id + ElementCount) is var index && index < StaticVariantCount ? VanillaPaintings[index].Size : PaintingSize.Smallest
        : VanillaPaintings.FirstOrDefault(entry => entry.Name.Replace("_", string.Empty, StringComparison.Ordinal).Equals(painting.Title, StringComparison.OrdinalIgnoreCase)) is { Name: not null } named
            ? named.Size
            : PaintingSize.Smallest;

    private static PaintingSize SizeOf(string name) =>
        VanillaPaintings.FirstOrDefault(entry => entry.Name == name) is { Name: not null } known ? known.Size : PaintingSize.Smallest;

    private readonly record struct PaintingSize(int Width, int Height)
    {
        public static PaintingSize Smallest => new(1, 1);
    }

    private sealed class Hanging
    {
        public BlockPos Block { get; set; }

        public Direction Direction { get; set; }

        public PaintingSize Size { get; set; } = PaintingSize.Smallest;

        /// <summary>The height of a leash knot in its block, or null for a frame or painting.</summary>
        public double? KnotHeight { get; init; }

        public Vec3d Position => At(Block);

        public Vec3d At(BlockPos block)
        {
            if (KnotHeight is { } height)
                return new Vec3d(block.X + 0.5, block.Y + height, block.Z + 0.5);

            // An even size has its centre on the edge of the block, to the left of the face and above.
            double left = Size.Width % 2 == 0 ? 0.5 : 0, up = Size.Height % 2 == 0 ? 0.5 : 0;
            (int leftX, int leftZ) = Direction switch
            {
                Direction.North => (-1, 0),
                Direction.West => (0, 1),
                Direction.South => (1, 0),
                Direction.East => (0, -1),
                _ => (0, 0),
            };
            return new Vec3d(
                block.X + 0.5 - (Direction.StepX() * WallDistance) + (left * leftX),
                block.Y + 0.5 - (Direction.StepY() * WallDistance) + up,
                block.Z + 0.5 - (Direction.StepZ() * WallDistance) + (left * leftZ));
        }
    }
}
