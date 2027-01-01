using Umpk.Game.World;
using Umpk.Geometry;
using Xunit;

namespace Umpk.Game.Tests.World;

/// <summary>Before 1.18 a chunk frame carries one biome array for the whole column rather than a container per section, so the column stores it once and every biome read goes through it.</summary>
public sealed class ColumnBiomesTests
{
    /// <summary>1.8 to 1.14 send one id per block column. Neighboring blocks can differ, which the 4x4x4 section grid cannot hold.</summary>
    [Fact]
    public void BlockColumns_ResolvePerBlockAtEveryHeight()
    {
        int[] ids = new int[256];
        ids[(5 << 4) | 3] = 2;
        ColumnBiomes biomes = ColumnBiomes.FromBlockColumns(ids);

        Assert.Equal(2, biomes.GetBiomeId(3, 0, 5));
        Assert.Equal(2, biomes.GetBiomeId(3, 255, 5));
        Assert.Equal(0, biomes.GetBiomeId(5, 0, 3));
        Assert.Equal(0, biomes.GetBiomeId(2, 0, 5));
    }

    /// <summary>1.15 to 1.17 send 4x4x4 cells in y, z, x order from the dimension floor, and vanilla clamps a height outside the array to its first or last layer.</summary>
    [Fact]
    public void Cells_ResolvePerQuarterCellAndClampTheHeight()
    {
        int[] ids = new int[32];
        ids[(1 << 4) | (2 << 2) | 3] = 7;
        ColumnBiomes biomes = ColumnBiomes.FromCells(ids);

        Assert.Equal(7, biomes.GetBiomeId(12, 4, 8));
        Assert.Equal(7, biomes.GetBiomeId(15, 7, 11));
        Assert.Equal(7, biomes.GetBiomeId(15, 200, 11));
        Assert.Equal(0, biomes.GetBiomeId(15, 3, 11));
        Assert.Equal(0, biomes.GetBiomeId(15, -5, 11));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(255)]
    [InlineData(1024)]
    public void BlockColumns_RefuseAnyLengthButOneIdPerColumn(int length) =>
        Assert.Throws<ArgumentException>(() => ColumnBiomes.FromBlockColumns(new int[length]));

    [Theory]
    [InlineData(0)]
    [InlineData(17)]
    public void Cells_RefuseAPartialLayer(int length) =>
        Assert.Throws<ArgumentException>(() => ColumnBiomes.FromCells(new int[length]));

    /// <summary>The caller keeps its array, so a later write to it must not reach the column.</summary>
    [Fact]
    public void TheIdsAreCopied()
    {
        int[] ids = new int[256];
        ColumnBiomes biomes = ColumnBiomes.FromBlockColumns(ids);
        ids[0] = 9;

        Assert.Equal(0, biomes.GetBiomeId(0, 0, 0));
    }

    /// <summary>A frame omits an all-air section before 1.18 but still states its biome, so the column array answers where no section exists. A partial frame carries no biomes and must keep the ones the full frame installed.</summary>
    [Fact]
    public void AWorldReadsTheColumnArray_WithoutASection_AndAcrossAPartialFrame()
    {
        Umpk.Game.World.World world = WorldTestData.NewWorld();
        int[] ids = new int[256];
        Array.Fill(ids, 1);
        ids[0] = 2;
        ChunkColumn column = world.LoadColumn(new ChunkPos(0, 0));
        column.SetBiomes(ColumnBiomes.FromBlockColumns(ids));
        int floor = world.Dimension.MinY;

        Assert.Equal(Identifier.Minecraft("ocean"), world.GetBiome(new BlockPos(0, floor + 100, 0)).Id);
        Assert.Equal(Identifier.Minecraft("desert"), world.GetBiome(new BlockPos(1, floor + 100, 0)).Id);
        Assert.True(world.GetBiome(new BlockPos(0, floor - 1, 0)).IsDefault);
        Assert.True(world.GetBiome(new BlockPos(0, column.MaxY, 0)).IsDefault);

        var partial = new ChunkColumn(new ChunkPos(0, 0), world.Dimension);
        partial.SetSection(0, ChunkSection.Filled(1));
        world.MergeColumnSections(partial);

        Assert.Equal(Identifier.Minecraft("ocean"), world.GetBiome(new BlockPos(0, floor, 0)).Id);
    }

    /// <summary>A decoded column sits on a placeholder dimension until the world installs it. The biomes must survive that re-bind, and both region modes must read them.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InstallAndRegionCapture_KeepTheColumnArray(bool demandFaulted)
    {
        Umpk.Game.World.World world = WorldTestData.NewWorld();
        var decoded = new ChunkColumn(new ChunkPos(-1, 2), WorldTestData.NewWorld().Dimension);
        int[] ids = new int[256];
        ids[(4 << 4) | 15] = 2;
        decoded.SetBiomes(ColumnBiomes.FromBlockColumns(ids));
        world.LoadColumn(decoded);

        var pos = new BlockPos(-1, world.Dimension.MinY + 20, 36);
        var min = new BlockPos(-20, world.Dimension.MinY, 30);
        var max = new BlockPos(4, world.Dimension.MinY + 40, 50);
        RegionSnapshot region = demandFaulted
            ? world.ViewRegion(min, max, includeBiomes: true)
            : world.CopyRegion(min, max, includeBiomes: true);

        Assert.Equal(Identifier.Minecraft("ocean"), world.GetBiome(pos).Id);
        Assert.Equal(2, region.GetBiomeId(pos));
        Assert.Equal(0, region.GetBiomeId(new BlockPos(-2, pos.Y, 36)));
        Assert.Equal(0, region.GetBiomeId(new BlockPos(2, pos.Y, 36)));
    }
}
