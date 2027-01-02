using Umpk.Nbt;

namespace Umpk.Text;

/// <summary>An inline picture (<c>object</c>, from 1.21.9): a sprite of an atlas or a player head, and the optional component that stands in for it where no picture can be shown. Mirrors <c>ObjectContents</c>.</summary>
public sealed record ObjectContent : ComponentContent
{
    /// <summary>Creates object content.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="picture"/> is null.</exception>
    public ObjectContent(ObjectPicture picture, Component? fallback = null)
    {
        ArgumentNullException.ThrowIfNull(picture);
        Picture = picture;
        Fallback = fallback;
    }

    /// <summary>The picture.</summary>
    public ObjectPicture Picture { get; }

    /// <summary>The component shown in place of the picture in plain text, or null for <see cref="ObjectPicture.Description"/>. On the wire from 26.1.</summary>
    public Component? Fallback { get; }

    /// <inheritdoc/>
    public override string TypeName => "object";

    /// <inheritdoc/>
    public override TResult Accept<TResult>(IComponentContentVisitor<TResult> visitor)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        return visitor.VisitObject(this);
    }
}

/// <summary>The picture of an <see cref="ObjectContent"/>: an <see cref="AtlasSpritePicture"/> or a <see cref="PlayerHeadPicture"/>. Mirrors <c>ObjectInfo</c>.</summary>
public abstract record ObjectPicture
{
    private protected ObjectPicture()
    {
    }

    /// <summary>The text that vanilla uses for the picture in plain text, such as <c>[block/stone]</c>.</summary>
    public abstract string Description { get; }
}

/// <summary>A sprite of a texture atlas. Mirrors <c>AtlasSprite</c>.</summary>
public sealed record AtlasSpritePicture : ObjectPicture
{
    /// <summary>The atlas that vanilla assumes when the wire form names none.</summary>
    public const string DefaultAtlas = "minecraft:blocks";

    /// <summary>Creates a sprite picture.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="sprite"/> or <paramref name="atlas"/> is null.</exception>
    public AtlasSpritePicture(string sprite, string atlas = DefaultAtlas)
    {
        ArgumentNullException.ThrowIfNull(sprite);
        ArgumentNullException.ThrowIfNull(atlas);
        Sprite = sprite;
        Atlas = atlas;
    }

    /// <summary>The sprite identifier, for example <c>minecraft:block/stone</c>.</summary>
    public string Sprite { get; }

    /// <summary>The atlas identifier.</summary>
    public string Atlas { get; }

    /// <inheritdoc/>
    public override string Description => ShortName(Atlas) == ShortName(DefaultAtlas) ? $"[{ShortName(Sprite)}]" : $"[{ShortName(Sprite)}@{ShortName(Atlas)}]";

    private static string ShortName(string id) => id.StartsWith("minecraft:", StringComparison.Ordinal) ? id["minecraft:".Length..] : id;
}

/// <summary>The head of a player skin. Mirrors <c>PlayerSprite</c>.</summary>
public sealed record PlayerHeadPicture : ObjectPicture
{
    /// <summary>Creates a player head picture.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="player"/> is null.</exception>
    public PlayerHeadPicture(NbtTag player, bool hat = true)
    {
        ArgumentNullException.ThrowIfNull(player);
        Player = player;
        Hat = hat;
    }

    /// <summary>The player profile in its data form: a name, or a compound with the optional members <c>name</c>, <c>id</c> and <c>properties</c> and the skin overrides.</summary>
    public NbtTag Player { get; }

    /// <summary>Whether the hat layer of the skin is drawn.</summary>
    public bool Hat { get; }

    /// <inheritdoc/>
    public override string Description
    {
        get
        {
            string? name = Player switch
            {
                NbtString text => text.Value,
                NbtCompound profile when profile.TryGet("name", out NbtString? text) => text.Value,
                _ => null,
            };
            return name is null ? "[unknown player head]" : $"[{name} head]";
        }
    }
}
