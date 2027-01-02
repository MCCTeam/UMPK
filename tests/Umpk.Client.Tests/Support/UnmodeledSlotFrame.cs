namespace Umpk.Client.Tests.Support;

/// <summary>A <c>container_set_slot</c> body that costs its packet, because its stack has a component without a codec. From protocol 770 every component has a codec, so the frame belongs to 769.</summary>
internal static class UnmodeledSlotFrame
{
    public const int Protocol = 769;

    /// <summary>The body: window 0, state 7, slot 36, then one stone with <c>minecraft:dyed_color</c> (component 34) in the 1.21.4 wire form, a color integer and a tooltip boolean.</summary>
    public const string Base64 = "AAcAJAEBAQAiABI0VgE=";

    public const int Length = 14;
}
