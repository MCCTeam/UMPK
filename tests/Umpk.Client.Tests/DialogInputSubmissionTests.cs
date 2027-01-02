using Microsoft.Extensions.Logging.Abstractions;
using Umpk.Client.Actions;
using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Dialogs;
using Umpk.Nbt;
using Umpk.Nbt.Snbt;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>What a pressed dialog button sends for the dialog's inputs: the tags of a <c>dynamic/custom</c> action and the text of a <c>dynamic/run_command</c> action.</summary>
public sealed class DialogInputSubmissionTests
{
    private const string Inputs = """
        {type:"minecraft:text",key:"name",label:"n",initial:"abc"},
        {type:"minecraft:boolean",key:"flag",label:"f",initial:1b,on_true:"on",on_false:"off"},
        {type:"minecraft:number_range",key:"num",label:"n",start:1f,end:10f,step:0.5f,initial:3f},
        {type:"minecraft:single_option",key:"pick",label:"p",options:[{id:"one"},{id:"two",initial:1b}]}
        """;

    private const string DynamicCustom = """{type:"minecraft:dynamic/custom",id:"umpk:go",additions:{num:"replaced",kept:5}}""";

    [Fact]
    public async Task DynamicCustom_SendsTheTagOfEachInputKind()
    {
        Assert.Equal("""{num:3.0f,kept:5,name:"abc",flag:1b,pick:"two"}""", SnbtPrinter.Print(await PayloadAsync(DynamicCustom, Inputs)));
    }

    [Theory]
    [InlineData("false", "7", "flag:0b", "num:7.0f")]
    [InlineData("true", "2.5", "flag:1b", "num:2.5f")]
    [InlineData("off", "1e1", "flag:0b", "num:10.0f")]
    [InlineData("on", "3", "flag:1b", "num:3.0f")]
    public async Task DynamicCustom_ConvertsSuppliedText(string flag, string number, params string[] expected)
    {
        string payload = SnbtPrinter.Print(await PayloadAsync(DynamicCustom, Inputs, new() { ["flag"] = flag, ["num"] = number, ["extra"] = "1" }));

        foreach (string member in expected)
            Assert.Contains(member, payload, StringComparison.Ordinal);

        Assert.Contains("extra:\"1\"", payload, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("flag", "maybe")]
    [InlineData("num", "many")]
    public async Task ATextThatTheInputCannotHold_IsRejected_AndTheDialogStaysOpen(string key, string text)
    {
        (DialogActions actions, RecordingSink sink, ClientState state) = Open(DynamicCustom, Inputs);

        await Assert.ThrowsAsync<ArgumentException>(() => actions.ClickAsync(0, new Dictionary<string, string> { [key] = text }));

        Assert.Empty(sink.Packets);
        Assert.True(state.Dialogs.IsShowing);
    }

    [Theory]
    [InlineData("start:1f,end:10f", "5.5", "5.5f")]
    [InlineData("start:0f,end:10f", "5", "5.0f")]
    [InlineData("start:4f,end:4f", "4", "4.0f")]
    [InlineData("start:0f,end:10f,initial:2f", "2", "2.0f")]
    [InlineData("start:1f,end:10f,initial:3.8f", "3.7999997", "3.7999997f")]
    [InlineData("start:1f,end:10f,step:0.1f,initial:3.8f", "3.8", "3.8f")]
    public async Task ANumber_StartsAtItsInitialValue_OrInTheMiddle(string range, string initial, string tag)
    {
        string input = $$"""{type:"minecraft:number_range",key:"num",label:"n",{{range}}}""";

        Assert.Equal(initial, Read(DynamicCustom, input).Inputs[0].InitialValue);
        Assert.Contains("num:" + tag, SnbtPrinter.Print(await PayloadAsync(DynamicCustom, input)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOptionWithoutAnInitialEntry_StartsAtTheFirst()
    {
        const string input = """{type:"minecraft:single_option",key:"pick",label:"p",options:[{id:"one"},{id:"two"}]}""";

        Assert.Contains("pick:\"one\"", SnbtPrinter.Print(await PayloadAsync(DynamicCustom, input)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task StaticCustom_SendsItsPayloadWithoutTheInputs()
    {
        Assert.Equal("{a:1}", SnbtPrinter.Print(await PayloadAsync("""{type:"minecraft:custom",id:"umpk:go",payload:{a:1}}""", Inputs)));
    }

    [Theory]
    [InlineData("/me said $(name)", "me said abc")]
    [InlineData("say $(name)$(flag) $(num) $(pick)!", "say abcon 3 two!")]
    [InlineData("say [$(missing)] $ $x", "say [] $ $x")]
    public async Task DynamicRunCommand_SubstitutesTheInitialValues(string template, string command)
    {
        Assert.Equal(command, await CommandAsync(template, null));
    }

    [Theory]
    [InlineData("name", "it's \"a\\b\"\n\u0001", "it\\'s \\\"a\\\\b\\\"\\n\\x01")]
    [InlineData("flag", "false", "off")]
    [InlineData("flag", "true", "on")]
    [InlineData("num", "7.0", "7")]
    [InlineData("num", "2.50", "2.5")]
    [InlineData("num", "0.0001", "1.0E-4")]
    [InlineData("num", "0.00123", "0.00123")]
    [InlineData("num", "-1.25e-5", "-1.25E-5")]
    [InlineData("num", "100000000", "100000000")]
    [InlineData("num", "1e10", "1.0E10")]
    [InlineData("pick", "one", "one")]
    public async Task DynamicRunCommand_SubstitutesSuppliedText(string key, string text, string expected)
    {
        Assert.Equal("say " + expected, await CommandAsync($"say $({key})", new() { [key] = text }));
    }

    [Theory]
    [InlineData("say hi")]
    [InlineData("say $(name")]
    [InlineData("say $(na-me)")]
    public async Task ATemplateThatVanillaRejects_RunsNothing(string template)
    {
        (DialogActions actions, RecordingSink sink, _) = Open($$"""{type:"minecraft:dynamic/run_command",template:"{{template}}"}""", Inputs);

        Assert.Equal(DialogClickOutcome.ActionNotPerformed, await actions.ClickAsync(0));
        Assert.Empty(sink.Packets);
    }

    // The dialogs name their cancel action in different fields: DialogScreen.onClose runs onCancel, which is the exit action of a button list, the no button of a confirmation and the only button of a notice.
    [Theory]
    [InlineData("""type:"minecraft:multi_action",actions:[{label:"go"}],exit_action:{label:"x",action:ACTION}""")]
    [InlineData("""type:"minecraft:dialog_list",dialogs:[],exit_action:{label:"x",action:ACTION}""")]
    [InlineData("""type:"minecraft:server_links",exit_action:{label:"x",action:ACTION}""")]
    [InlineData("""type:"minecraft:confirmation",yes:{label:"y"},no:{label:"n",action:ACTION}""")]
    [InlineData("""type:"minecraft:notice",action:{label:"ok",action:ACTION}""")]
    public async Task Cancel_RunsTheCancelActionOfEachDialogType(string fields)
    {
        Assert.Equal("me left", await CancelAsync(fields, """{type:"minecraft:run_command",command:"/me left"}"""));
        Assert.Equal("me said abc 3", await CancelAsync(fields, """{type:"minecraft:dynamic/run_command",template:"/me said $(name) $(num)"}"""));
        Assert.Equal("umpk:go {a:1}", await CancelAsync(fields, """{type:"minecraft:custom",id:"umpk:go",payload:{a:1}}"""));
        Assert.Equal("""umpk:go {name:"abc",flag:1b,num:3.0f,pick:"two"}""", await CancelAsync(fields, """{type:"minecraft:dynamic/custom",id:"umpk:go"}"""));
    }

    [Theory]
    [InlineData("""type:"minecraft:confirmation",yes:{label:"y",action:ACTION},no:{label:"n"}""")]
    [InlineData("""type:"minecraft:multi_action",actions:[{label:"go",action:ACTION}]""")]
    [InlineData("type:\"minecraft:notice\"")]
    public async Task Cancel_WithoutACancelAction_OnlyCloses(string fields)
    {
        Assert.Null(await CancelAsync(fields, """{type:"minecraft:run_command",command:"/me left"}"""));
    }

    private static async Task<string?> CancelAsync(string fields, string action)
    {
        string dialog = $$"""{title:"t",inputs:[{{Inputs}}],{{fields.Replace("ACTION", action, StringComparison.Ordinal)}}}""";
        (DialogActions actions, RecordingSink sink, ClientState state) = Open(Assert.IsType<Dialog>(DialogNbt.Read(SnbtParser.ParseCompound(dialog))));

        await actions.CancelAsync();

        Assert.False(state.Dialogs.IsShowing);
        return sink.Packets.Count == 0 ? null : Assert.Single(sink.Packets) switch
        {
            ServerboundChatCommandPacket command => command.Command,
            ServerboundCustomClickActionPacket custom => custom.Id + " " + SnbtPrinter.Print(custom.Payload!),
            object other => other.ToString(),
        };
    }

    private static async Task<string> CommandAsync(string template, Dictionary<string, string>? values)
    {
        (DialogActions actions, RecordingSink sink, ClientState state) = Open($$"""{type:"minecraft:dynamic/run_command",template:"{{template}}"}""", Inputs);

        Assert.Equal(DialogClickOutcome.CommandSent, await actions.ClickAsync(0, values));
        Assert.False(state.Dialogs.IsShowing);
        return Assert.IsType<ServerboundChatCommandPacket>(Assert.Single(sink.Packets)).Command;
    }

    private static async Task<NbtTag> PayloadAsync(string action, string inputs, Dictionary<string, string>? values = null)
    {
        (DialogActions actions, RecordingSink sink, _) = Open(action, inputs);

        Assert.Equal(DialogClickOutcome.ActionSent, await actions.ClickAsync(0, values));
        return Assert.IsType<NbtTag>(Assert.IsType<ServerboundCustomClickActionPacket>(Assert.Single(sink.Packets)).Payload, exactMatch: false);
    }

    private static Dialog Read(string action, string inputs) =>
        Assert.IsType<Dialog>(DialogNbt.Read(SnbtParser.ParseCompound($$$"""{type:"minecraft:notice",title:"t",inputs:[{{{inputs}}}],action:{label:"go",action:{{{action}}}}}""")));

    private static (DialogActions Actions, RecordingSink Sink, ClientState State) Open(string action, string inputs) => Open(Read(action, inputs));

    private static (DialogActions Actions, RecordingSink Sink, ClientState State) Open(Dialog dialog)
    {
        JavaVersion version = JavaVersions.V1_21_6;
        var state = new ClientState(new ClientFeatures().Normalized());
        var sink = new RecordingSink();
        var services = new ClientSessionServices
        {
            Version = version,
            Options = new ClientOptions(),
            Policies = new ClientPolicies(),
            State = state,
            Wire = new WireIndex(version),
            Logger = NullLogger.Instance,
            Scheduler = new Umpk.Hosting.ChannelSessionScheduler(),
        };
        state.Dialogs.Show(dialog, null);
        return (new DialogActions(sink, services, TestChatActions.Build(sink, services)), sink, state);
    }
}
