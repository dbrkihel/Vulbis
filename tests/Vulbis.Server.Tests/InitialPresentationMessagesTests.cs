using Vulbis.Protocol.Game;
using Vulbis.Protocol.Game.Wire;
using Vulbis.Server.Network;
using Xunit;

namespace Vulbis.Server.Tests;

public sealed class InitialPresentationMessagesTests
{
    private static readonly GameCodec Wire = new();
    internal static InitialPresentationMessages Empty { get; } = new(
        () => new(0), () => new(null), () => new(null), () => new(null), () => new("", null));

    [Fact]
    public void Live_configuration_is_explicit_server_policy_with_distinct_tokens_and_rewards()
    {
        var policy = InitialPresentationMessages.GuildPolicy();
        Assert.Equal(new GuildActivityConfiguration(32441, 12, 3, 2, 32442, 100), policy.Activity);
        Assert.Equal(86_400_000, policy.ActivityDelayMs);
        Assert.Equal(new GuildContributionConfiguration(10000, 10, 100, 10), policy.Contribution);
        Assert.Equal(-1, InitialPresentationMessages.AllowedEmblemCategories);
    }

    [Fact]
    public void Palette_uses_RGB_slots_and_keeps_holes_inheritance_order_and_last_assignment()
    {
        Assert.Equal(new[] { 0x112233, -1, 0x556677 },
            InitialPresentationMessages.Palette([0x03556677, 0x01112233]));
        Assert.Equal(new[] { 0x112233, -1, 0xabcdef },
            InitialPresentationMessages.Palette([0x01112233, -1, 0x03abcdef]));
        Assert.Equal(new[] { 0, 0x112233, -1 }, InitialPresentationMessages.Palette([0, 0x112233, -1]));
        Assert.Equal(new[] { 0x556677 }, InitialPresentationMessages.Palette([0x01112233, 0x01556677]));
        Assert.Empty(InitialPresentationMessages.Palette([]));
        Assert.Throws<OverflowException>(() => InitialPresentationMessages.Palette([(long)uint.MaxValue + 1]));
    }

    [Fact]
    [Trait("Needs", "ImportedData")]
    public void Live_palette_reads_the_selected_characters_persisted_colors_and_refreshes_without_capture_data()
    {
        var character = new Vulbis.Server.DbCharacter { Id = 71_001,
            Breed = 18, Sex = 1, Colors = new(0x112233, null, 0xABCDEF, null, 0, 0xFFFFFF) };
        // Its own database, so that no palette of the world's can answer for this character.
        using var world = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        world.Open();
        Vulbis.Server.Database.Migrations.ColorPalettePalettesMigration.Apply(world);
        var messages = InitialPresentationMessages.Live(character, world);
        using var context = SessionContext.Push(GameSession.SinSocket());
        Assert.Equal(-1, messages.Capabilities().GuildEmblemSymbolCategory);
        var colors = messages.Colors().CharacterColors!;
        Assert.Equal(1, colors.SlotsUnlocked);
        Assert.Equal(Vulbis.Server.Managers.ColorPaletteManager.TotalSlots, colors.SlotsTotal);
        var defaults = Vulbis.Server.Managers.BreedLookCatalog.Get(character.Breed, character.Sex)!.Colors;
        Assert.Equal(new[] { 0x112233, (int)defaults[1], 0xABCDEF, (int)defaults[3], 0, 0xFFFFFF },
            Assert.Single(colors.ColorPalettes).Colors);
        character.Colors = new(0x556677, null, null, null, null, null);
        Assert.Equal(new[] { 0x556677, (int)defaults[1], (int)defaults[2], (int)defaults[3],
            (int)defaults[4], (int)defaults[5] }, Assert.Single(messages.Colors().CharacterColors!.ColorPalettes).Colors);
        Assert.Equal(0x112233, colors.ColorPalettes[0].Colors[0]);
        Assert.Equal(0xABCDEF, colors.ColorPalettes[0].Colors[2]);
    }

    [Fact]
    public void Aura_carries_the_main_aura_and_none_is_absent()
    {
        // The client reads lym's tag 1 as the main aura: «…» shows nothing without it.
        Assert.Empty(Wire.ReadEnvelope(Wire.Encode(new(InitialPresentationMessages.Aura(0)))).Content.Value);
#if !VULBIS_MODERN_PROTOCOL
        Assert.Equal(new byte[] { 0x08, 0xce, 0x01 }, Wire.ReadEnvelope(Wire.Encode(new(InitialPresentationMessages.Aura(206)))).Content.Value.ToByteArray());
#endif
        Assert.Null(InitialPresentationMessages.Aura(0).AuraEmoteId);
        Assert.Equal(206, InitialPresentationMessages.Aura(206).AuraEmoteId);
        Assert.Null(Empty.Aura().AuraEmoteId);
    }

    [Fact]
    public void Color_and_recursive_look_snapshots_are_detached_and_keep_meaningful_absence()
    {
        var colors = new List<int> { -1, 0, 0x112233 };
        var palettes = new List<ColorPalette> { new(colors), new([]) };
        var skins = new List<int> { 81_001, 81_002 };
        var child = new EntityLook(colors, 3, 2, [55], skins, []);
        var children = new List<SubEntityInformation> { new(child, 2, SubEntityBindingPointCategory.HookPointCategoryMountDriver) };
        var root = new EntityLook(colors, 3, 71_001, [100], skins, children);
        var messages = new InitialPresentationMessages(() => new(int.MinValue),
            () => new(new(4, palettes, 13)), () => new(null), () => new(null), () => new("owned-look", root));
        var appearance = messages.Colors();
        var look = messages.Look();
        colors.Clear();
        skins.Clear();
        children.Clear();
        palettes.Clear();
        Assert.Equal(int.MinValue, messages.Capabilities().GuildEmblemSymbolCategory);
        Assert.Equal(4, appearance.CharacterColors!.SlotsUnlocked);
        Assert.Equal(13, appearance.CharacterColors.SlotsTotal);
        Assert.Equal(new[] { -1, 0, 0x112233 }, appearance.CharacterColors.ColorPalettes[0].Colors);
        Assert.Empty(appearance.CharacterColors.ColorPalettes[1].Colors);
        Assert.Equal("owned-look", look.OutfitId);
        Assert.Equal(new[] { 81_001, 81_002 }, look.Look!.Skins);
        Assert.Equal(new[] { -1, 0, 0x112233 }, Assert.Single(look.Look.SubEntities).SubEntityLook.Colors);
        Assert.Null(Empty.Colors().CharacterColors);
        Assert.Null(Empty.Configuration().GuildConfiguration);
        Assert.Null(Empty.Look().Look);
    }

    public static IEnumerable<object[]> DeliveryFailures => new[] { typeof(SequenceNumberEvent), typeof(CharacterCapabilitiesEvent),
        typeof(ConfigurationEvent), typeof(CharacterAppearanceCollectionEvent) }
        .SelectMany(type => new[] { new object[] { type, false }, new object[] { type, true } });

    private static GameEntryInitialMessages Initial(SessionState state, InitialPresentationMessages messages) => new([], [], state,
        new([], _ => []), 0, 0, () => new([]), () => new("1970-01-01T00:00:00.000Z", []), () => new([]),
        () => GameEntryInitialMessagesTests.Selection(), () => new(0, []), () => new([]), () => null, () => null,
        AfterSelectionMessagesTests.Empty, messages);

    private sealed class Recipient
    {
        internal List<byte[]> Packets { get; } = [];
        internal Codec Codec { get; }
        internal GameSession Session { get; }
        internal Recipient(Func<GameFrame, Exception?>? codecFailure = null, Func<byte[], Task>? send = null)
        {
            Codec = new(codecFailure);
            Session = new(Codec, async packet => { Packets.Add(packet); if (send != null) await send(packet); });
        }
    }
    private sealed class Codec(Func<GameFrame, Exception?>? failure) : IGameCodec
    {
        internal List<GameFrame> Frames { get; } = [];
        internal int Decodes { get; private set; }
        public GameFrame Decode(ReadOnlySpan<byte> payload) { Decodes++; throw new Exception("Unexpected decode"); }
        public byte[] Encode(GameFrame frame)
        {
            Frames.Add(frame);
            if (failure?.Invoke(frame) is { } error) throw error;
            return Wire.Encode(frame);
        }
    }
}
