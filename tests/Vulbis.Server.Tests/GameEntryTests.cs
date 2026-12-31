using Google.Protobuf;
using Vulbis.Protocol.Game;
using Vulbis.Protocol.Game.Wire;
using Vulbis.Server.Network;
using Xunit;

namespace Vulbis.Server.Tests;

public sealed class GameEntryTests
{
    private static readonly GameCodec Codec = new();

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Entry_requests_use_session_codec_and_preserve_first_selection_semantics(int uid)
    {
        var codec = new GameMessagingTests.CountingCodec();
        var session = new GameSession(codec, _ => Task.CompletedTask);
        GameRequest[] requests = [new IdentificationRequest("ticket", "fr"), new CharacterListRequest(),
            new CharacterSelectionRequest(987654321), new CharacterFirstSelectionRequest(true, 987654321),
            new SequenceNumberRequest(12), new ContextCreationRequest(), new ContextReadyRequest(42),
            new MapInformationRequest(42), new PingRequest(false), new FightPingsRequest(),
            new CharacterForceSelectionReadyRequest(), new GuildWeeklyResetDateRequest()];
        foreach (var request in requests)
        {
            byte[] bytes = Codec.Encode(new(request, uid));
            var decoded = GameNodeProxy.DecodeRequest(session, bytes);
            Assert.NotNull(decoded);
            Assert.Equal(request, decoded.Content);
            Assert.Equal(uid, decoded.Uid);
        }
        Assert.Equal(requests.Length, codec.Decodes);
        Assert.IsType<MapMovementConfirmRequest>(GameNodeProxy.DecodeRequest(session,
            Codec.Encode(new(new MapMovementConfirmRequest(), uid)))!.Content);
        Assert.Equal(requests.Length + 1, codec.Decodes);
    }

    [Fact]
    public void Wrong_envelopes_and_malformed_requests_leave_typed_decoding_unavailable_for_raw_fallthrough()
    {
        var session = new GameSession(Codec, _ => Task.CompletedTask);
        // Old selection tests used event envelopes for requests; the typed boundary rejects them.
        byte[] eventEnvelope = ConnectionProtocol.Push("kvw", Pb.New().Var(1, 42).Build());
        Assert.Null(GameNodeProxy.DecodeRequest(session, eventEnvelope));
        Assert.Null(GameNodeProxy.DecodeRequest(session, [0xff]));
    }

    [Fact]
    public void Ticket_binding_is_single_use_keeps_launch_language_and_entry_requires_a_character()
    {
        var first = new GameSession(Codec, _ => Task.CompletedTask);
        var second = new GameSession(Codec, _ => Task.CompletedTask);
        var ticket = SessionRegistry.Issue(90_000_001, 290, "fr");
        var identify = new IdentificationRequest(ticket.Value, "en");
        Assert.False(GameEntryDispatch.IsAllowed(first, new CharacterSelectionRequest(42)));
        Assert.False(GameEntryDispatch.IsAllowed(first, new CharacterForceSelectionReadyRequest()));
        Assert.False(GameEntryDispatch.IsAllowed(first, new FightPingsRequest()));
        Assert.True(GameEntryDispatch.BindTicket(first, identify));
        Assert.False(GameEntryDispatch.BindTicket(second, identify));
        Assert.Equal(90_000_001, first.AccountId);
        Assert.Equal(290, first.ServerId);
        Assert.Equal("fr", first.State.Language);
        Assert.False(GameEntryDispatch.IsAllowed(first, identify));
        Assert.True(GameEntryDispatch.IsAllowed(first, new CharacterFirstSelectionRequest(false, 42)));
        Assert.True(GameEntryDispatch.IsAllowed(first, new CharacterForceSelectionReadyRequest()));
        Assert.False(GameEntryDispatch.IsAllowed(first, new FightPingsRequest()));
        Assert.False(GameEntryDispatch.IsAllowed(first, new GuildWeeklyResetDateRequest()));
        Assert.False(GameEntryDispatch.IsAllowed(first, new SequenceNumberRequest(1)));
        first.State.CharacterId = 42;
        first.EnterWorld();
        Assert.True(GameEntryDispatch.IsAllowed(first, new SequenceNumberRequest(1)));
        Assert.True(GameEntryDispatch.IsAllowed(first, new MapInformationRequest(42)));
        Assert.True(GameEntryDispatch.IsAllowed(first, new FightPingsRequest()));
        Assert.True(GameEntryDispatch.IsAllowed(first, new GuildWeeklyResetDateRequest()));
        Assert.False(GameEntryDispatch.IsAllowed(first, new CharacterForceSelectionReadyRequest()));
        Assert.False(GameEntryDispatch.IsAllowed(first, new CharacterSelectionRequest(43)));
        Assert.False(second.IsAuthenticated);
    }

    [Fact]
    public async Task Welcome_constructs_semantic_events_in_existing_order()
    {
        var codec = new WelcomeCodec();
        var frames = new List<GameFrame>();
        var session = new GameSession(codec, token =>
        {
            frames.Add(codec.Pending[token]);
            codec.Pending.Remove(token);
            return Task.CompletedTask;
        });
        session.BindAccount(90_000_002, 290, "fr");
        await ConnectionProtocol.SendWelcomeAsync(session, [], withList: false);
        Assert.Equal(new[] { typeof(AuthenticationTicketAcceptedEvent), typeof(TimeEvent), typeof(ServerSettingsEvent),
            typeof(OptionalFeaturesEvent), typeof(AccountCapabilitiesEvent), typeof(AccountRightsEvent),
            typeof(TrustStatusEvent), typeof(ServerSessionReadyEvent), typeof(AccountSubscriptionElapsedDurationUpdateEvent) },
            frames.Select(frame => frame.Content.GetType()));
        Assert.Equal(9, codec.Frames.Count);
        Assert.Empty(codec.Pending);
        Assert.All(frames, frame => Assert.Null(frame.Uid));
        Assert.Equal(new ServerSettingsEvent(30, ServerType.Classical, true, false, 0, "fr"), frames[2].Content);
        Assert.Equal(new AccountCapabilitiesEvent(CharacterCreationRights.Allowed, true, Hierarchy.RolePlayer),
            frames[4].Content);
        Assert.Equal(new AccountRightsEvent(new(false, false, false, false)), frames[5].Content);
        Assert.Equal(new TrustStatusEvent(true), frames[6].Content);
        Assert.Equal(new ServerSessionReadyEvent(), frames[7].Content);
        Assert.Equal(new AccountSubscriptionElapsedDurationUpdateEvent(0), frames[8].Content);
    }

    [Fact]
    public async Task Welcome_settings_use_each_owning_session_despite_a_conflicting_ambient_session()
    {
        var ambientCodec = new WelcomeCodec();
        var ambient = new GameSession(ambientCodec, _ => throw new Exception("Unexpected ambient delivery"));
        ambient.BindAccount(90_000_003, 290, "fr");
        using var scope = SessionContext.Push(ambient);

        foreach (var language in new[] { "es", "en" })
        {
            var codec = new WelcomeCodec();
            var own = new GameSession(codec, token =>
            {
                Assert.True(codec.Pending.Remove(token));
                return Task.CompletedTask;
            });
            own.BindAccount(language == "es" ? 90_000_004 : 90_000_005, 290, language);
            await ConnectionProtocol.SendWelcomeAsync(own, [], withList: false);

            Assert.Equal(new ServerSettingsEvent(30, ServerType.Classical, true, false, 0, language),
                Assert.Single(codec.Frames.Select(frame => frame.Content).OfType<ServerSettingsEvent>()));
            Assert.Empty(codec.Pending);
            Assert.Same(ambient, SessionContext.Actual);
        }

        Assert.Empty(ambientCodec.Frames);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Settings_delivery_failure_propagates_and_stops_the_welcome(bool codecFailure)
    {
        var failure = new IOException("settings delivery failed");
        var codec = new WelcomeCodec(codecFailure ? failure : null);
        var delivered = new List<GameFrame>();
        int transports = 0;
        var session = new GameSession(codec, token =>
        {
            transports++;
            var frame = codec.Pending[token];
            codec.Pending.Remove(token);
            if (!codecFailure && frame.Content is ServerSettingsEvent) return Task.FromException(failure);
            delivered.Add(frame);
            return Task.CompletedTask;
        });
        session.BindAccount(90_000_006, 290, "fr");

        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() =>
            ConnectionProtocol.SendWelcomeAsync(session, [], withList: true)));

        Assert.Equal(new[] { typeof(AuthenticationTicketAcceptedEvent), typeof(TimeEvent), typeof(ServerSettingsEvent) },
            codec.Frames.Select(frame => frame.Content.GetType()));
        Assert.Equal(2, delivered.Count);
        Assert.Equal(codecFailure ? 2 : 3, transports);
        Assert.Empty(codec.Pending);
    }

    private sealed class WelcomeCodec(Exception? settingsFailure = null) : IGameCodec
    {
        internal List<GameFrame> Frames { get; } = [];
        internal Dictionary<byte[], GameFrame> Pending { get; } = [];

        public byte[] Encode(GameFrame frame)
        {
            Frames.Add(frame);
            if (frame.Content is ServerSettingsEvent && settingsFailure != null) throw settingsFailure;
            byte[] token = [0xfe, 0xff];
            Pending.Add(token, frame);
            return token;
        }

        public GameFrame Decode(ReadOnlySpan<byte> payload)
            => throw new InvalidOperationException("Unexpected decode during semantic welcome construction");
    }

    [Fact]
    public async Task Semantic_projection_handles_field_order_and_packed_repeated_values()
    {
        // Independently authored field order and unpacked list; byte equality would reject both.
        byte[][] packets = [ConnectionProtocol.Push("lqu", Pb.New().Var(2, 123456789).Var(1, 120).Build()),
            ConnectionProtocol.Push("kqu", Pb.New().Var(1, 3).Var(1, 7).Var(1, 13).Build()),
            ConnectionProtocol.Push("jru", Pb.New().Var(2, 154010371).Build())];
        var codec = new GameMessagingTests.CountingCodec();
        var sent = new List<byte[]>();
        var session = new GameSession(codec, bytes => { sent.Add(bytes); return Task.CompletedTask; });
        foreach (var packet in packets) await GameEntryMessages.SendAsync(session, packet);
        Assert.Equal(3, codec.Encodes);
        Assert.Equal(new TimeEvent(120, 123456789), Codec.Decode(sent[0]).Content);
        Assert.Equal(new[] { 3, 7, 13 }, Assert.IsType<OptionalFeaturesEvent>(Codec.Decode(sent[1]).Content).Features);
        Assert.Equal(new MapCurrentEvent(154010371), Codec.Decode(sent[2]).Content);
    }
}
