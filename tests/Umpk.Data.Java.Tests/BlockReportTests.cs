using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Umpk;
using Umpk.Game.Registries;
using Xunit;

namespace Umpk.Data.Java.Tests;

/// <summary>The block registry against the block report of the official servers (<c>java -DbundlerMainClass=net.minecraft.data.Main -jar server.jar --reports</c>, file <c>reports/blocks.json</c>).</summary>
public sealed class BlockReportTests
{
    private const string Mobs = "zombie,skeleton,creeper,dragon,wither_skeleton,piglin,custom_head";
    private const string Instruments113 = "harp,basedrum,snare,hat,bass,flute,bell,guitar,chime,xylophone";
    private const string Instruments114 = Instruments113 + ",iron_xylophone,cow_bell,didgeridoo,bit,banjo,pling";
    private const string Instruments1193 = Instruments114 + "," + Mobs;
    private const string Instruments261 = Instruments114 + ",trumpet,trumpet_exposed,trumpet_oxidized,trumpet_weathered," + Mobs;

    /// <summary>For each protocol: the versions that speak it, their number of blocks, and the SHA-256 of all blocks of the report in state order, as <see cref="Describe"/> writes them. <c>tools/extraction/block_report_digest.py</c> computes a row from a report.</summary>
    public static TheoryData<int, string, int, string> Reports => new()
    {
        { 393, "1.13", 593, "B2D5314D989F281DF341360E2A1634C638072CD9BE894008875FBEB92754D468" },
        { 401, "1.13.1", 598, "7B478E9A90D38600E98A294378A2D9BE255EC40FB0A7B2957BBF44AB91E1B143" },
        { 404, "1.13.2", 598, "7B478E9A90D38600E98A294378A2D9BE255EC40FB0A7B2957BBF44AB91E1B143" },
        { 477, "1.14", 676, "740010DBC7D2C2B3EEF0113BE1E85AE273DD88E81483DC3331C74D51E5945302" },
        { 480, "1.14.1", 676, "740010DBC7D2C2B3EEF0113BE1E85AE273DD88E81483DC3331C74D51E5945302" },
        { 485, "1.14.2", 676, "740010DBC7D2C2B3EEF0113BE1E85AE273DD88E81483DC3331C74D51E5945302" },
        { 490, "1.14.3", 676, "740010DBC7D2C2B3EEF0113BE1E85AE273DD88E81483DC3331C74D51E5945302" },
        { 498, "1.14.4", 676, "740010DBC7D2C2B3EEF0113BE1E85AE273DD88E81483DC3331C74D51E5945302" },
        { 573, "1.15", 680, "36429D6B6C0EBC5FF1F0C17C2F96D5FFE0CC03AA03656E6AA05A3DEDFF6AC6E1" },
        { 575, "1.15.1", 680, "36429D6B6C0EBC5FF1F0C17C2F96D5FFE0CC03AA03656E6AA05A3DEDFF6AC6E1" },
        { 578, "1.15.2", 680, "36429D6B6C0EBC5FF1F0C17C2F96D5FFE0CC03AA03656E6AA05A3DEDFF6AC6E1" },
        { 735, "1.16", 763, "4E3B4BEDA6F0AB241D0D71FD33430F9D27695963507862A5F33176E3323AB67B" },
        { 736, "1.16.1", 763, "4E3B4BEDA6F0AB241D0D71FD33430F9D27695963507862A5F33176E3323AB67B" },
        { 751, "1.16.2", 763, "B57FB10980938B60D1B45FD390F283B9D5891C0A79A793FA00DF678A8EA0335B" },
        { 753, "1.16.3", 763, "B57FB10980938B60D1B45FD390F283B9D5891C0A79A793FA00DF678A8EA0335B" },
        { 754, "1.16.4-1.16.5", 763, "B57FB10980938B60D1B45FD390F283B9D5891C0A79A793FA00DF678A8EA0335B" },
        { 755, "1.17", 898, "20A93FB695C6FD203C31DE99A3670453ACF05FBE9A9BCDEDF504CE7ABA396893" },
        { 756, "1.17.1", 898, "20A93FB695C6FD203C31DE99A3670453ACF05FBE9A9BCDEDF504CE7ABA396893" },
        { 757, "1.18-1.18.1", 898, "20A93FB695C6FD203C31DE99A3670453ACF05FBE9A9BCDEDF504CE7ABA396893" },
        { 758, "1.18.2", 898, "20A93FB695C6FD203C31DE99A3670453ACF05FBE9A9BCDEDF504CE7ABA396893" },
        { 759, "1.19", 933, "B511BFD52E4D42B9DCB32CD53162A59BC074FFD5CD9B5BFD70ECBECAD1E2C3A1" },
        { 760, "1.19.1-1.19.2", 933, "B511BFD52E4D42B9DCB32CD53162A59BC074FFD5CD9B5BFD70ECBECAD1E2C3A1" },
        { 761, "1.19.3", 972, "26ABDD715BC0A4E90D393BA57C88D93867D4A090E98E3C907A87B5E83E5B68CE" },
        { 762, "1.19.4", 998, "6817E054FA476D460BE0115F47E929A691EBE702EFF73F838E3D4B1511F60605" },
        { 763, "1.20-1.20.1", 1003, "1107D10C6EF9766BA322DACF5E29C99D16CE87008E9AFB7C8B5558AB4C41743B" },
        { 764, "1.20.2", 1003, "5B2D337FC1D204186CD02247BF64928A4B9678768F346A62E778C2D87E9246CD" },
        { 765, "1.20.3-1.20.4", 1058, "6C87332D052B415AF92850C11EE71DDF009A91CBAF3C5AD3CE3C40555C89E2AE" },
        { 766, "1.20.5-1.20.6", 1060, "60F69967F82373E57751BF35B30D69BB05A72A37328D6C90BF62471B806B1507" },
        { 767, "1.21-1.21.1", 1060, "60F69967F82373E57751BF35B30D69BB05A72A37328D6C90BF62471B806B1507" },
        { 768, "1.21.2-1.21.3", 1084, "D2C77D5B2283B94C154E5E7BFE3724AD80A7B250D7D5577A25776D729A92A105" },
        { 769, "1.21.4", 1095, "636CB857285E0109D4C32E62F1503D2E636D2439EB2644978E82D6F8DC89C6DD" },
        { 770, "1.21.5", 1104, "F0C0B832A01CCF7E710CF553A32DAEBE81F83314CA76904C6EE323F8439CE03E" },
        { 771, "1.21.6", 1105, "533DA589C740858FA99E14C8C47F8E398A0C2143F6EDE48FB4CD64FD7E3BE38C" },
        { 772, "1.21.7-1.21.8", 1105, "533DA589C740858FA99E14C8C47F8E398A0C2143F6EDE48FB4CD64FD7E3BE38C" },
        { 773, "1.21.9-1.21.10", 1166, "F7B31835372E98981EC2AB4B5B13387D355B1FBB99B42301CC54E2CEFAB22FAD" },
        { 774, "1.21.11", 1166, "F7B31835372E98981EC2AB4B5B13387D355B1FBB99B42301CC54E2CEFAB22FAD" },
        { 775, "26.1-26.1.2", 1168, "1EDE4BB1FF6C9399E4E9CD8E1D18CE7D8BE0D8A1EAFE04D362C1300EDB121BF3" },
        { 776, "26.2", 1196, "2DDBEA0212F0E690B02DE067308B7E46CEF551CEF912BF22DECC74B345894274" },
        { 777, "26.3", 1286, "E0E9BA1EA1BB5B362F20236505C5C64B194319B3E522FC91CADF2BA1BFDB2501" },
        { 778, "26.4", 1311, "C81F4CDF5CA9F8FE241A900216E2EE1FAE3AA3E9753A6D4599775C33BD5BC9E7" },
        { 779, "26.4.1", 1311, "C81F4CDF5CA9F8FE241A900216E2EE1FAE3AA3E9753A6D4599775C33BD5BC9E7" },
    };

    /// <summary>A property without values, a wrong value name and a wrong value order all change the digest.</summary>
    [Theory]
    [MemberData(nameof(Reports))]
    public void Every_Block_Has_The_States_And_Values_Of_The_Report(int protocol, string versions, int blockCount, string digest)
    {
        RegistryEntry<BlockDefinition>[] blocks = [.. JavaGameData.Registries(protocol).Blocks.OrderBy(static block => block.Value.MinStateId)];

        Assert.Equal(blockCount, blocks.Length);
        Assert.Equal([], blocks.Where(static block => block.Value.Properties.Any(static property => property.Values.Count == 0)).Select(block => $"{versions}: {block.Id} has no values"));
        Assert.Equal(digest, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(blocks.Select(Describe))))));
    }

    [Theory]
    [InlineData(393, "note_block", "instrument", Instruments113)]
    [InlineData(404, "note_block", "instrument", Instruments113)]
    [InlineData(477, "note_block", "instrument", Instruments114)]
    [InlineData(760, "note_block", "instrument", Instruments114)]
    [InlineData(761, "note_block", "instrument", Instruments1193)]
    [InlineData(774, "note_block", "instrument", Instruments1193)]
    [InlineData(775, "note_block", "instrument", Instruments261)]
    [InlineData(779, "note_block", "instrument", Instruments261)]
    [InlineData(763, "pitcher_crop", "half", "upper,lower")]
    [InlineData(779, "pitcher_crop", "half", "upper,lower")]
    [InlineData(768, "creaking_heart", "creaking", "disabled,dormant,active")]
    [InlineData(773, "oak_shelf", "side_chain", "unconnected,right,center,left")]
    [InlineData(779, "poplar_shelf", "side_chain", "unconnected,right,center,left")]
    [InlineData(776, "potent_sulfur", "potent_sulfur_state", "dry,wet,dormant,erupting,continuous")]
    [InlineData(779, "potent_sulfur", "potent_sulfur_state", "dry,wet,dormant,erupting,continuous")]
    public void A_Property_Has_The_Values_Of_The_Report(int protocol, string block, string property, string values)
    {
        Assert.True(JavaGameData.Registries(protocol).Blocks.TryGet(Identifier.Minecraft(block), out RegistryEntry<BlockDefinition> entry));
        Assert.Equal(values.Split(','), Assert.Single(entry.Value.Properties, candidate => candidate.Name == property).Values);
    }

    private static string Describe(RegistryEntry<BlockDefinition> block) =>
        string.Create(CultureInfo.InvariantCulture, $"{block.Id} {block.Value.MinStateId} {block.Value.MaxStateId} {block.Value.DefaultStateId}")
        + string.Concat(block.Value.Properties.Select(static property => $" {property.Name}={string.Join(',', property.Values)}")) + "\n";
}
