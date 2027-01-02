using System.Globalization;
using Umpk.Text.Serialization;

namespace Umpk.Text;

/// <summary>Flattens a <see cref="Component"/> tree into a sequence of <see cref="StyledRun"/>s: style inheritance resolved, translation keys substituted, and (optionally) legacy section-sign codes decoded. One shared traversal supports renderers with different sinks; <see cref="Component.ToPlainText"/> uses the same walk with legacy-code decoding disabled.</summary>
/// <remarks>A translation template may repeat an argument, so a small nested component can expand exponentially. The walk stops after 65536 text parts, the limit vanilla 26.4 applies to <c>FormattedText.visit</c>, and everything up to that point is kept.</remarks>
public static class ComponentFlattener
{
    // FormattedText.DEFAULT_MAX_ITERATION.
    private const int MaxParts = 65536;

    // Vanilla counts only parts that hold text, which leaves repeated empty arguments and the total length of repeated long parts unbounded. Every component and every character of a template or text costs one unit, and 8 MiB is the largest uncompressed packet, so only a component that repeats its arguments reaches this.
    private const int MaxWork = 8_388_608;

    /// <summary>Flattens <paramref name="component"/>, pushing each resolved run to <paramref name="sink"/> in document order. Generic over <typeparamref name="TSink"/> so a struct sink devirtualizes and the walk performs no allocation beyond what the sink itself allocates.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="component"/> is null.</exception>
    public static void Flatten<TSink>(Component component, TSink sink, in ComponentFlattenOptions options)
        where TSink : IStyledRunSink
    {
        ArgumentNullException.ThrowIfNull(component);
        var budget = new WalkBudget(int.MaxValue);
        AppendComponent(component, options.BaseStyle, sink, options, ref budget);
    }

    // The walk behind Component.ToPlainText: the output is cut to exactly maxCharacters, as vanilla's FormattedText.getString(int) does.
    internal static void FlattenWithin<TSink>(Component component, TSink sink, in ComponentFlattenOptions options, int maxCharacters)
        where TSink : IStyledRunSink
    {
        var budget = new WalkBudget(maxCharacters);
        AppendComponent(component, options.BaseStyle, sink, options, ref budget);
    }

    /// <summary>Flattens <paramref name="component"/> into a list of runs.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="component"/> is null.</exception>
    public static IReadOnlyList<StyledRun> Flatten(Component component, in ComponentFlattenOptions options)
    {
        var runs = new List<StyledRun>();
        Flatten(component, new ListSink(runs), options);
        return runs;
    }

    /// <summary>Flattens <paramref name="component"/> into a list of runs, using the vanilla defaults.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="component"/> is null.</exception>
    public static IReadOnlyList<StyledRun> Flatten(Component component) =>
        Flatten(component, ComponentFlattenOptions.Default);

    /// <summary>Flattens <paramref name="component"/> into a list of runs, resolving translation keys through <paramref name="translations"/> and otherwise using the vanilla defaults.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="component"/> is null.</exception>
    public static IReadOnlyList<StyledRun> Flatten(Component component, ITranslationSource? translations) =>
        Flatten(component, ComponentFlattenOptions.For(translations));

    private static void AppendComponent<TSink>(Component component, Style inherited, TSink sink, in ComponentFlattenOptions options, ref WalkBudget budget)
        where TSink : IStyledRunSink
    {
        if (!budget.TakeWork(1))
            return;

        Style effective = component.Style.ApplyTo(inherited);
        AppendContent(component.Content, effective, sink, options, ref budget);
        foreach (Component child in component.Children)
        {
            if (budget.Exhausted)
                return;

            AppendComponent(child, effective, sink, options, ref budget);
        }
    }

    private static void AppendContent<TSink>(ComponentContent content, Style style, TSink sink, in ComponentFlattenOptions options, ref WalkBudget budget)
        where TSink : IStyledRunSink
    {
        switch (content)
        {
            case TextContent text:
                AppendText(text.Text, style, sink, options, ref budget);
                break;

            case TranslatableContent translatable:
                AppendTranslatable(translatable, style, sink, options, ref budget);
                break;

            case SelectorContent selector:
                AppendRun(selector.Pattern, style, sink, ref budget);
                break;

            case KeybindContent keybind:
                AppendRun(keybind.Keybind, style, sink, ref budget);
                break;

            case NbtContent nbt:
                AppendRun(nbt.NbtPath, style, sink, ref budget);
                break;

            case ObjectContent { Fallback: { } fallback }:
                AppendComponent(fallback, style, sink, options, ref budget);
                break;

            case ObjectContent { Picture: var picture }:
                AppendRun(picture.Description, style, sink, ref budget);
                break;

            case ScoreContent:
                // No live scoreboard here; resolving against game state is a host concern.
                break;
        }
    }

    // Literal text may carry legacy section-sign codes (some servers send them even in modern JSON components). Decode those through LegacyText.Decompose so the codes turn into styled runs instead of leaking into StyledRun.Text; the decoded runs' accumulator starts at the current effective style.
    private static void AppendText<TSink>(string text, Style style, TSink sink, in ComponentFlattenOptions options, ref WalkBudget budget)
        where TSink : IStyledRunSink
    {
        if (text.Length == 0)
            return;

        if (options.DecodeLegacyCodes && text.IndexOf(LegacyText.Prefix) >= 0)
        {
            // One part however many runs the codes split it into: vanilla decodes them after the visit.
            if (!budget.TakePart(ref text))
                return;

            LegacyText.Decompose(text, style, sink);
            return;
        }

        AppendRun(text, style, sink, ref budget);
    }

    // Literal segments between placeholders go through AppendText (so embedded legacy codes decode), and argument components recurse with the outer style as their inherited parent, so each argument resolves its own style against the style in scope at the placeholder.
    private static void AppendTranslatable<TSink>(TranslatableContent content, Style style, TSink sink, in ComponentFlattenOptions options, ref WalkBudget budget)
        where TSink : IStyledRunSink
    {
        string? template = null;
        if (options.Translations is not null && options.Translations.TryResolve(content.Key, out string? resolved))
            template = resolved;

        template ??= content.Fallback ?? content.Key;

        int autoIndex = 0;
        int i = 0;
        while (i < template.Length && !budget.Exhausted)
        {
            char c = template[i];
            if (c != '%')
            {
                int start = i;
                while (i < template.Length && template[i] != '%')
                    i++;

                AppendText(template[start..i], style, sink, options, ref budget);
                continue;
            }

            int groupStart = i;
            i++;
            if (i >= template.Length)
            {
                // Trailing lone percent; vanilla translation-template decomposition throws, we emit it verbatim.
                AppendRun("%", style, sink, ref budget);
                break;
            }

            // Optional positional index: digits followed by '$'.
            int explicitIndex = -1;
            int digitsStart = i;
            while (i < template.Length && char.IsAsciiDigit(template[i]))
                i++;

            if (i > digitsStart && i < template.Length && template[i] == '$')
            {
                // A position too large for an int addresses no argument.
                explicitIndex = int.TryParse(template.AsSpan(digitsStart, i - digitsStart), NumberStyles.None, CultureInfo.InvariantCulture, out int position) ? position - 1 : int.MaxValue;
                i++;
            }
            else
            {
                // Not a positional group; rewind to just after the percent.
                i = digitsStart;
            }

            if (i >= template.Length)
            {
                AppendRun("%", style, sink, ref budget);
                break;
            }

            char conversion = template[i];
            i++;
            if (!budget.TakeWork(i - groupStart))
                return;

            switch (conversion)
            {
                case '%':
                    AppendRun("%", style, sink, ref budget);
                    break;

                case 's':
                    int argIndex = explicitIndex >= 0 ? explicitIndex : autoIndex++;
                    if (argIndex >= 0 && argIndex < content.Args.Count)
                        AppendComponent(content.Args[argIndex], style, sink, options, ref budget);

                    // Out-of-range index; vanilla getArgument throws, we emit nothing for that slot.
                    break;

                default:
                    // Unsupported conversion; vanilla translation-template decomposition throws TranslatableFormatException, we emit '%' plus the char verbatim. Real case: 1.8.9's commands.setworldspawn.success is "Set the world spawn point to (%d, %d, %d)".
                    AppendRun("%", style, sink, ref budget);
                    AppendRun(conversion.ToString(), style, sink, ref budget);
                    break;
            }
        }
    }

    private static void AppendRun<TSink>(string text, Style style, TSink sink, ref WalkBudget budget)
        where TSink : IStyledRunSink
    {
        if (text.Length == 0 || !budget.TakePart(ref text))
            return;

        sink.Accept(new StyledRun(text, style));
    }

    // What one walk may still visit. It is passed by reference so every branch of the recursion draws on the same allowance.
    private struct WalkBudget
    {
        private int _parts = MaxParts;
        private int _work = MaxWork;
        private int _characters;

        public WalkBudget(int maxCharacters) => _characters = maxCharacters;

        public bool Exhausted { get; private set; }

        public bool TakeWork(int units)
        {
            if (Exhausted || _work <= 0)
            {
                Exhausted = true;
                return false;
            }

            _work -= units;
            return true;
        }

        // Takes one text part and cuts it to the characters that are left.
        public bool TakePart(ref string text)
        {
            if (_parts == 0 || _characters == 0)
                Exhausted = true;

            if (!TakeWork(text.Length))
                return false;

            _parts--;
            if (text.Length > _characters)
                text = text[.._characters];

            _characters -= text.Length;
            return true;
        }
    }

    // Wraps a List<StyledRun> as a reference-semantic struct sink: the struct is copied by value through the recursive walk, but every copy shares the same underlying list.
    private readonly struct ListSink : IStyledRunSink
    {
        private readonly List<StyledRun> _runs;

        public ListSink(List<StyledRun> runs) => _runs = runs;

        public void Accept(in StyledRun run) => _runs.Add(run);
    }
}
