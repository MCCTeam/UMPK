using System.Globalization;
using Umpk.Game.Blocks;
using Umpk.Game.Registries;
using Umpk.Geometry;

namespace Umpk.Physics.Tests.Fixtures.Movement;

/// <summary>A voxel world whose block table comes from a recorded movement file, so shapes, friction and factors are the game's own.</summary>
public sealed class RecordedWorld : IPhysicsWorldView
{
    private readonly Table _table;
    private readonly Dictionary<BlockPos, int> _blocks = [];

    private RecordedWorld(Table table) => _table = table;

    /// <summary>Reads the <c>block</c> lines of a recording.</summary>
    public static Table ReadTable(IEnumerable<string> lines) => new(lines.Where(line => line.StartsWith("block\t", StringComparison.Ordinal)));

    /// <summary>An empty world over a block table.</summary>
    public static RecordedWorld Create(Table table) => new(table);

    /// <summary>Fills an inclusive box with one recorded state.</summary>
    public void Fill(BlockPos from, BlockPos to, string state)
    {
        int id = _table.IdOf(state);
        for (int x = from.X; x <= to.X; x++)
            for (int y = from.Y; y <= to.Y; y++)
                for (int z = from.Z; z <= to.Z; z++)
                    _blocks[new BlockPos(x, y, z)] = id;

    }

    /// <inheritdoc/>
    public BlockState GetBlock(BlockPos pos) => new(_table, _blocks.GetValueOrDefault(pos));

    /// <inheritdoc/>
    public ReadOnlySpan<Aabb> GetCollisionShapes(BlockState state) => _table.ShapeOf(state.StateId);

    /// <inheritdoc/>
    public BlockCollisionQueryEra CollisionQueryEra => _table.HasGrids ? BlockCollisionQueryEra.Modern : BlockCollisionQueryEra.BoundingBoxes;

    /// <inheritdoc/>
    public BlockCollisionGrid? GetCollisionGrid(BlockState state) => _table.GridOf(state.StateId);

    /// <inheritdoc/>
    public bool IsChunkLoaded(BlockPos pos) => true;

    /// <summary>The recorded block states. State 0 is air.</summary>
    public sealed class Table : IBlockDataSource
    {
        private readonly List<Row> _rows = [new("air", [], 0.6F, 1F, 1F, BlockFlags.Air, [], null)];
        private readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal) { ["minecraft:air"] = 0 };

        internal Table(IEnumerable<string> lines)
        {
            foreach (string line in lines)
            {
                string[] parts = line.Split('\t');
                if (_ids.ContainsKey(parts[1]))
                    continue;

                string[] name = parts[1].Split('[');
                Dictionary<string, string> properties = name.Length == 1
                    ? []
                    : name[1].TrimEnd(']').Split(',').Select(pair => pair.Split('=')).ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
                BlockFlags flags = BlockFlags.None;
                foreach (string flag in parts[5].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    flags |= flag switch
                    {
                        "air" => BlockFlags.Air,
                        "fluid" => BlockFlags.Fluid,
                        "waterlogged" => BlockFlags.Waterlogged,
                        "climbable" => BlockFlags.Climbable,
                        "blocks" => BlockFlags.BlocksMotion,
                        _ => throw new FormatException(flag),
                    };

                Aabb[] shape = [.. parts[6].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(ReadBox)];
                _ids.Add(parts[1], _rows.Count);
                _rows.Add(new Row(name[0]["minecraft:".Length..], properties, Number(parts[2]), Number(parts[3]), Number(parts[4]), flags, shape, parts.Length > 7 ? ReadGrid(name[0], parts, shape) : null));
            }

            string[] paths = [.. _rows.Select(row => row.Path).Distinct()];
            Blocks = Registry.FromEntries(
                Identifier.Minecraft("block"),
                [.. Enumerable.Range(0, paths.Length)],
                [.. paths.Select(Identifier.Minecraft)],
                paths.Select((_, i) => new BlockDefinition(i, i, i)).ToArray());
            _blockIds = [.. _rows.Select(row => Array.IndexOf(paths, row.Path))];

            static BlockCollisionGrid? ReadGrid(string block, string[] parts, Aabb[] boxes)
            {
                // The shape of these two depends on the body, so a session has no grid for them.
                if (block is "minecraft:scaffolding" or "minecraft:powder_snow")
                    return null;

                double[] x = Planes(parts[7]), y = Planes(parts[8]), z = Planes(parts[9]);
                var cells = new List<int>();
                for (int i = 0; i < (x.Length - 1) * (y.Length - 1) * (z.Length - 1); i++)
                {
                    int planeZ = i % (z.Length - 1), planeXy = i / (z.Length - 1), planeY = planeXy % (y.Length - 1), planeX = planeXy / (y.Length - 1);
                    double middleX = (x[planeX] + x[planeX + 1]) / 2.0, middleY = (y[planeY] + y[planeY + 1]) / 2.0, middleZ = (z[planeZ] + z[planeZ + 1]) / 2.0;
                    if (boxes.Any(box => box.MinX < middleX && middleX < box.MaxX && box.MinY < middleY && middleY < box.MaxY && box.MinZ < middleZ && middleZ < box.MaxZ))
                        cells.Add(i);
                }

                bool fullBlock = boxes is [{ MinX: 0.0, MinY: 0.0, MinZ: 0.0, MaxX: 1.0, MaxY: 1.0, MaxZ: 1.0 }] && cells.Count == 1;
                return boxes.Length == 0 ? new BlockCollisionGrid([], [], [], [], []) : new BlockCollisionGrid(x, y, z, cells.ToArray(), boxes, fullBlock);
            }

            static double[] Planes(string text) => [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(part => double.Parse(part, CultureInfo.InvariantCulture))];
            static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);
            static Aabb ReadBox(string text)
            {
                double[] v = [.. text.Split(' ').Select(part => double.Parse(part, CultureInfo.InvariantCulture))];
                return new Aabb(v[0], v[1], v[2], v[3], v[4], v[5]);
            }
        }

        private readonly int[] _blockIds;

        internal bool HasGrids => _rows.Any(row => row.Grid is not null);

        internal BlockCollisionGrid? GridOf(int stateId) => _rows[stateId].Grid;

        internal int IdOf(string state) => _ids[state];

        internal ReadOnlySpan<Aabb> ShapeOf(int stateId) => _rows[stateId].Shape;

        /// <inheritdoc/>
        public Registry<BlockDefinition> Blocks { get; }

        /// <inheritdoc/>
        public int UnknownStateId => 0;

        /// <inheritdoc/>
        public bool IsLegacy => false;

        /// <inheritdoc/>
        public int StateCount => _rows.Count;

        /// <inheritdoc/>
        public bool IsValidState(int stateId) => stateId >= 0 && stateId < _rows.Count;

        /// <inheritdoc/>
        public int GetBlockNetworkId(int stateId) => _blockIds[stateId];

        /// <inheritdoc/>
        public int GetDefaultStateId(int blockNetworkId) => Array.IndexOf(_blockIds, blockNetworkId);

        /// <inheritdoc/>
        public BlockFlags GetFlags(int stateId) => _rows[stateId].Flags;

        /// <inheritdoc/>
        public float GetFriction(int stateId) => _rows[stateId].Friction;

        /// <inheritdoc/>
        public float GetSpeedFactor(int stateId) => _rows[stateId].SpeedFactor;

        /// <inheritdoc/>
        public float GetJumpFactor(int stateId) => _rows[stateId].JumpFactor;

        /// <inheritdoc/>
        public IReadOnlyList<string> GetPropertyNames(int stateId) => [.. _rows[stateId].Properties.Keys];

        /// <inheritdoc/>
        public bool TryGetPropertyValue(int stateId, string propertyName, out string value)
        {
            bool found = _rows[stateId].Properties.TryGetValue(propertyName, out string? text);
            value = text ?? string.Empty;
            return found;
        }

        /// <inheritdoc/>
        public bool TryDecodeLegacy(int stateId, out int blockId, out int meta)
        {
            blockId = meta = -1;
            return false;
        }

        /// <inheritdoc/>
        public int EncodeLegacy(int blockId, int meta) => (blockId << 4) | meta;

        private sealed record Row(string Path, Dictionary<string, string> Properties, float Friction, float SpeedFactor, float JumpFactor, BlockFlags Flags, Aabb[] Shape, BlockCollisionGrid? Grid);
    }
}
