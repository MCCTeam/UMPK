namespace Umpk.Game.World;

/// <summary>The biome ids of a whole chunk column, in the form every protocol before 1.18 sends them. From 1.18 biomes ride in each <see cref="ChunkSection"/> instead. Immutable, so a region snapshot can share it with the live column.</summary>
/// <remarks>Two layouts exist. Through 1.14.4 there is one id per block column and height does not matter. From 1.15 to 1.17.1 there is one id per 4x4x4 cell, counted from the dimension floor.</remarks>
public sealed class ColumnBiomes
{
    private const int BlockColumnCount = ChunkSection.Size * ChunkSection.Size;
    private const int CellsPerLayer = ChunkSection.BiomeSize * ChunkSection.BiomeSize;

    private readonly int[] _ids;
    private readonly bool _perBlockColumn;

    private ColumnBiomes(int[] ids, bool perBlockColumn)
    {
        _ids = ids;
        _perBlockColumn = perBlockColumn;
    }

    /// <summary>Creates the 1.8-1.14.4 layout: 256 ids indexed <c>(z * 16) + x</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="ids"/> does not hold exactly 256 ids.</exception>
    public static ColumnBiomes FromBlockColumns(ReadOnlySpan<int> ids)
    {
        if (ids.Length != BlockColumnCount)
            throw new ArgumentException($"A per-block biome array must have {BlockColumnCount} entries.", nameof(ids));

        return new ColumnBiomes(ids.ToArray(), perBlockColumn: true);
    }

    /// <summary>Creates the 1.15-1.17.1 layout: 4x4x4 cells indexed <c>((y * 4) + z) * 4 + x</c> from the dimension floor.</summary>
    /// <exception cref="ArgumentException"><paramref name="ids"/> is empty or does not hold whole layers of 16 cells.</exception>
    public static ColumnBiomes FromCells(ReadOnlySpan<int> ids)
    {
        if (ids.IsEmpty || ids.Length % CellsPerLayer != 0)
            throw new ArgumentException($"A biome cell array must hold whole layers of {CellsPerLayer} entries.", nameof(ids));

        return new ColumnBiomes(ids.ToArray(), perBlockColumn: false);
    }

    /// <summary>Reads the raw biome id at a block. A height outside the array reads its nearest layer, as vanilla does.</summary>
    /// <param name="x">The local block X, from 0 to 15.</param>
    /// <param name="heightAboveFloor">The block Y counted from the dimension floor.</param>
    /// <param name="z">The local block Z, from 0 to 15.</param>
    public int GetBiomeId(int x, int heightAboveFloor, int z)
    {
        if (_perBlockColumn)
            return _ids[(z * ChunkSection.Size) + x];

        int layer = Math.Clamp(heightAboveFloor >> 2, 0, (_ids.Length / CellsPerLayer) - 1);
        return _ids[ChunkSection.BiomeIndex(x >> 2, layer, z >> 2)];
    }
}
