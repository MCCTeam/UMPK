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
    public bool IsChunkLoaded(BlockPos pos) => true;

    /// <summary>The recorded block states. State 0 is air.</summary>
    public sealed class Table : IBlockDataSource
    {
        private readonly List<Row> _rows = [new("air", [], 0.6F, 1F, 1F, BlockFlags.Air, [])];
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
                _rows.Add(new Row(name[0]["minecraft:".Length..], properties, Number(parts[2]), Number(parts[3]), Number(parts[4]), flags, shape));
            }

            string[] paths = [.. _rows.Select(row => row.Path).Distinct()];
            Blocks = Registry.FromEntries(
                Identifier.Minecraft("block"),
                [.. Enumerable.Range(0, paths.Length)],
                [.. paths.Select(Identifier.Minecraft)],
                paths.Select((_, i) => new BlockDefinition(i, i, i)).ToArray());
            _blockIds = [.. _rows.Select(row => Array.IndexOf(paths, row.Path))];

            static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);
            static Aabb ReadBox(string text)
            {
                double[] v = [.. text.Split(' ').Select(part => double.Parse(part, CultureInfo.InvariantCulture))];
                return new Aabb(v[0], v[1], v[2], v[3], v[4], v[5]);
            }
        }

        private readonly int[] _blockIds;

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

        private sealed record Row(string Path, Dictionary<string, string> Properties, float Friction, float SpeedFactor, float JumpFactor, BlockFlags Flags, Aabb[] Shape);
    }
}
