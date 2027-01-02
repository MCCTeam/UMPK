using Microsoft.Extensions.Logging;
using Umpk.Client.Events;
using Umpk.Client.Internal;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Actions;

/// <summary>Session-level actions: client settings, respawn, and abilities toggles. Cookie/transfer handling lives in the connection flow.</summary>
public sealed class SessionActions
{
    private readonly IPacketSink _sink;
    private readonly ClientSessionServices _services;

    internal SessionActions(IPacketSink sink, ClientSessionServices services)
    {
        _sink = sink;
        _services = services;
    }

    /// <summary>Announces the client information / settings in the play phase. Every field the negotiated version carries is written; fields it does not carry are omitted, so the same options are safe to pass on any version.</summary>
    /// <param name="options">The settings to announce, or <see langword="null"/> to use the session's configured <see cref="ClientOptions.ClientInformation"/>.</param>
    /// <param name="ct">Cancels the send.</param>
    public Task SetClientSettingsAsync(ClientInformationOptions? options = null, CancellationToken ct = default)
    {
        // The play-phase announce needs the play-phase record. Sending the configuration-phase one here resolved no codec in the Play/Serverbound registry and threw for every version.
        ClientInformationOptions effective = options ?? _services.Options.ClientInformation;
        return _sink.SendAsync(effective.ToPlayPacket(), ct).AsTask();
    }

    /// <summary>How long <see cref="RespawnAsync"/> waits for the server's clientbound respawn before it reports that nothing was confirmed. A respawn is a single round trip on a server that accepts it.</summary>
    public static readonly TimeSpan DefaultRespawnConfirmationWindow = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Requests a respawn after death and reports what the server is known to have done about it, instead of reporting the completed send as a respawn.
    ///
    /// <para><c>client_command</c> with the perform-respawn action is the protocol's route out of the death screen. The server returns without doing anything when the player is alive and did not just win the game, and sends nothing back to say so, so a caller that treats the completed send as a respawn is reporting a state change the server explicitly declined to make. The acknowledgement is the clientbound respawn packet itself, the signal a client waits for before it leaves the death screen.</para>
    ///
    /// <para>Health is read BEFORE the send: once the server respawns the player, the health is 20 again, so the only moment "you were not dead" can be established is before the request goes out. It refines the failure into <see cref="RespawnOutcome.NotDead"/> but never refuses the send, because the won-the-game respawn out of the End is also made by a living player and gating on health there would turn a false success into a false failure.</para>
    ///
    /// <para>When the server turned the death screen off (<see cref="Umpk.Client.State.SelfState.ImmediateRespawn"/>), the client sends this request itself as soon as the player dies, and a host does not need to call this method.</para>
    /// </summary>
    /// <exception cref="InvalidOperationException"><see cref="ClientSessionServices.Events"/> is null on this session. A poll-only send cannot tell an observed refusal from silence, so this refuses rather than degrading to a guess.</exception>
    public async Task<RespawnOutcome> RespawnAsync(CancellationToken ct = default)
    {
        EventBus events = _services.Events
            ?? throw new InvalidOperationException(
                $"{nameof(RespawnAsync)} requires an event bus (ClientSessionServices.Events), and none is wired on this session.");

        // Read before the send: once the server respawns the player the health is 20 again, so the only moment "you were not dead" can be established is before the request goes out.
        float healthBeforeSend = _services.Self.Health;

        // Armed before the send, for the same reason the dig confirmation and the spawn signal are: the respawn can be applied before the send's own task resumes.
        var respawned = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable subscription = events.Subscribe<Respawned>(_ => respawned.TrySetResult(true));

        await SendClientCommandAsync(ClientCommandAction.PerformRespawn, ct).ConfigureAwait(false);

        await Task.WhenAny(
            respawned.Task, Task.Delay(DefaultRespawnConfirmationWindow, _services.Time, ct)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        // Ask the respawn itself, not the task that ended the wait: on a busy thread pool the timer can overtake a respawn that arrived first.
        if (respawned.Task.IsCompleted)
            return RespawnOutcome.Confirmed;

        return healthBeforeSend > 0f ? RespawnOutcome.NotDead : RespawnOutcome.Unconfirmed;
    }

    /// <summary>Asks the server to send the player's statistics (<c>client_command</c> with the request-stats action). The reply is <c>award_stats</c>, which is decoded from 26.3 and reaches packet observers as <see cref="ClientboundAwardStatsPacket"/>. Older versions leave the reply undecoded.</summary>
    public Task RequestStatisticsAsync(CancellationToken ct = default) =>
        SendClientCommandAsync(ClientCommandAction.RequestStats, ct);

    /// <summary>Asks the server for the values of its game rules. The reply is <c>game_rule_values</c>, which reaches packet observers as <see cref="ClientboundGameRuleValuesPacket"/>. A vanilla server answers only a player with operator rights.</summary>
    /// <exception cref="ActionNotSupportedException">The negotiated version is older than 26.1; ask <see cref="ClientActionCapabilities.CanSetGameRules"/> first.</exception>
    public Task RequestGameRulesAsync(CancellationToken ct = default)
    {
        RequireGameRules(nameof(RequestGameRulesAsync));
        return SendClientCommandAsync(ClientCommandAction.RequestGameRuleValues, ct);
    }

    /// <summary>Asks the server to change game rules. A vanilla server drops the request of a player without operator rights and any value that the rule cannot hold, and tells every operator about each rule that it changed.</summary>
    /// <param name="values">Each game rule id with its new value in text form, for example <c>minecraft:keep_inventory</c> and <c>true</c>. 26.4.1 accepts at most 256 registered rules of 64 characters each.</param>
    /// <param name="ct">Cancels the send.</param>
    /// <exception cref="ActionNotSupportedException">The negotiated version is older than 26.1; ask <see cref="ClientActionCapabilities.CanSetGameRules"/> first.</exception>
    public Task SetGameRulesAsync(IReadOnlyList<KeyValuePair<Identifier, string>> values, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        RequireGameRules(nameof(SetGameRulesAsync));
        return _sink.SendAsync(new ServerboundSetGameRulePacket([.. values]), ct).AsTask();
    }

    private void RequireGameRules(string action)
    {
        if (!_services.Capabilities.CanSetGameRules)
            throw new ActionNotSupportedException(action, WorldPackets.Serverbound.SetGameRule.Id, _services.Version.Version.Protocol);
    }

    private Task SendClientCommandAsync(ClientCommandAction action, CancellationToken ct) =>
        _sink.SendAsync(new ServerboundClientCommandPacket(action), ct).AsTask();

    /// <summary>Toggles the flying ability and notifies the server.</summary>
    public async Task SetFlyingAsync(bool flying, CancellationToken ct = default)
    {
        _services.State.Self.Flying = flying;
        byte flags = (byte)(flying ? 0x02 : 0x00);
        await _sink.SendAsync(new ServerboundPlayerAbilitiesPacket(flags), ct).ConfigureAwait(false);
    }
}
