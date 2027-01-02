using Umpk.Game.Blocks;

namespace Umpk.Client.Actions;

/// <summary>The original copper waxing result after the existing activation, cooldown and permission phases.</summary>
internal static class VanillaHoneycombUse
{
    private const int HoneycombIntroduced = 755;
    private const int CompleteCopperSetIntroduced = 777;

    public static bool TryPredict(int protocol, Identifier item, BlockState clicked, bool localSwing, out BlockUsePrediction prediction)
    {
        prediction = BlockUsePrediction.Unknown;
        if (protocol < HoneycombIntroduced || !item.IsMinecraft || item.Path != "honeycomb")
            return false;
        if (!clicked.Block.Id.IsMinecraft)
            return true;
        ReadOnlySpan<char> block = clicked.Block.Id.Path;
        bool waxed = block.StartsWith("waxed_", StringComparison.Ordinal);
        if (waxed)
            block = block[6..];
        if (protocol >= CompleteCopperSetIntroduced)
        {
            // WAXABLES pairs every unwaxed block of every copper family, and each other block passes.
            prediction = !waxed && IsCopperFamily(block) ? BlockUsePrediction.Success(localSwing) : BlockUsePrediction.Pass;
            return true;
        }
        // Every applicable original WAXABLES map contains these sixteen source blocks and excludes their already-waxed counterparts. Other targets retain unknown knowledge.
        if (block is "copper_block" or "exposed_copper" or "weathered_copper" or "oxidized_copper"
            or "cut_copper" or "exposed_cut_copper" or "weathered_cut_copper" or "oxidized_cut_copper"
            or "cut_copper_slab" or "exposed_cut_copper_slab" or "weathered_cut_copper_slab" or "oxidized_cut_copper_slab"
            or "cut_copper_stairs" or "exposed_cut_copper_stairs" or "weathered_cut_copper_stairs" or "oxidized_cut_copper_stairs")
            prediction = waxed ? BlockUsePrediction.Pass : BlockUsePrediction.Success(localSwing);
        return true;
    }

    private static bool IsCopperFamily(ReadOnlySpan<char> block)
    {
        bool weathered = false;
        foreach (string stage in s_stages)
            if (block.StartsWith(stage, StringComparison.Ordinal))
            {
                block = block[stage.Length..];
                weathered = true;
                break;
            }
        return block is "cut_copper" or "cut_copper_slab" or "cut_copper_stairs" or "chiseled_copper" or "copper_door" or "copper_trapdoor" or "copper_bars" or "copper_grate" or "copper_bulb"
            or "copper_chest" or "copper_golem_statue" or "lightning_rod" or "copper_lantern" or "copper_chain" || (weathered ? block is "copper" : block is "copper_block");
    }

    private static readonly string[] s_stages = ["exposed_", "weathered_", "oxidized_"];
}
