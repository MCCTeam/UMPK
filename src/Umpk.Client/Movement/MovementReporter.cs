using Umpk.Client.Internal;
using Umpk.Client.State;
using Umpk.Geometry;
using Umpk.Physics;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Movement;

/// <summary>Owns vanilla's ordinary local-player publication state. Controller input, entity sprint edges and at most one movement variant are emitted from one eligible logical tick. Protocol 47 sends its legacy status-only form even for an unchanged pose; later eras elide unchanged ticks. Every era still refreshes position after 20 ticks. Explicit action sends and teleport echoes do not mutate this cadence.</summary>
internal sealed class MovementReporter(ClientSessionServices services)
{
    private const int InputFlagsMinProtocol = 768;
    private const int NoShiftPlayerCommandMinProtocol = 771;
    private const int LegacyMovementCadenceMaxProtocol = 47;
    private const int BlockEntityPublicationMinProtocol = 777;
    private const int SinglePositionPerTickMinProtocol = 777;
    private const int PositionReminderTicks = 20;

    private Vec3d _lastPosition;
    private float _lastYaw;
    private float _lastPitch;
    private bool _lastOnGround = true;
    private bool _lastHorizontalCollision;
    private MovementInput _lastInput;
    private bool _inputPrimed;
    private bool _legacyShift;
    private int _positionReminder;
    private volatile bool _positionRequested;

    /// <summary>The local player's ride, whose packets replace the ordinary movement packets.</summary>
    internal VehicleRider Rider { get; } = new(services);

    // 26.2 LocalPlayer.tick sends position during the entity phase; 26.3 Minecraft.tick calls LocalPlayer.sendChanges after tickBlockEntities.
    internal bool ReportsAfterBlockEntities => services.Version.Version.Protocol >= BlockEntityPublicationMinProtocol;

    // 26.3 ServerGamePacketListenerImpl.handleMovePlayer disconnects on a second position before handleClientTickEnd clears receivedPositionThisTick. 26.2 accepts any number.
    internal bool AllowsOnePositionPerTick => services.Version.Version.Protocol >= SinglePositionPerTickMinProtocol;

    internal void Reset()
    {
        _positionRequested = false;
        _lastPosition = default;
        _lastYaw = 0;
        _lastPitch = 0;
        _lastOnGround = true;
        _lastHorizontalCollision = false;
        _lastInput = MovementInput.None;
        _inputPrimed = true;
        _legacyShift = false;
        _positionReminder = 0;
        Rider.Reset();
    }

    /// <summary>Records a successful explicit shift command, which 1.21.2 to 1.21.5 send next to the input flags.</summary>
    internal void RecordExplicitShift(bool sneaking) => _legacyShift = sneaking;

    /// <summary>Records a successful explicit input send without touching movement cadence.</summary>
    internal void RecordExplicitInput(MovementInput input)
    {
        _lastInput = input;
        _inputPrimed = true;
        if (services.Version.Version.Protocol < NoShiftPlayerCommandMinProtocol)
            _legacyShift = input.Sneak;
    }

    /// <summary>Makes the current tick, or the next one, publish a position even if the player did not move. Safe off the session loop.</summary>
    internal void RequestPosition() => _positionRequested = true;

    /// <summary>Publishes a requested position that <see cref="ReportAsync"/> did not already carry, because physics, the camera or <c>AutoSendPosition</c> kept it from reporting. Runs immediately before the tick-end marker.</summary>
    internal async ValueTask ReportRequestedPositionAsync(Func<object, string, ValueTask<bool>> send)
    {
        if (!_positionRequested)
            return;

        _positionRequested = false;
        SelfState self = services.State.Self;
        var packet = new ServerboundMovePlayerPosRotPacket(
            self.Position.X, self.Position.Y, self.Position.Z, self.Yaw, self.Pitch, self.OnGround, HorizontalCollision: false);
        if (!await send(packet, "move_player").ConfigureAwait(false))
            _positionRequested = true;
    }

    /// <summary>Publishes one eligible physics tick in vanilla order.</summary>
    internal async ValueTask ReportAsync(
        MovementInput requested,
        PhysicsState state,
        bool sendPosition,
        Func<object, string, ValueTask<bool>> send)
    {
        ArgumentNullException.ThrowIfNull(send);

        await ReportInputAsync(requested, send).ConfigureAwait(false);
        await ReportSprintAsync(state.IsSprinting, send).ConfigureAwait(false);

        if (!sendPosition)
            return;

        _positionReminder++;
        bool positionRequested = _positionRequested;
        _positionRequested = false;
        bool moved = positionRequested
            || PositionReportPolicy.HasMoved(_lastPosition, state.Position)
            || _positionReminder >= PositionReminderTicks;
        bool rotated = state.Yaw != _lastYaw || state.Pitch != _lastPitch;
        bool statusChanged = state.OnGround != _lastOnGround
            || state.HorizontalCollision != _lastHorizontalCollision;

        object? packet = (moved, rotated, statusChanged) switch
        {
            (true, true, _) => new ServerboundMovePlayerPosRotPacket(
                state.Position.X, state.Position.Y, state.Position.Z,
                state.Yaw, state.Pitch, state.OnGround, state.HorizontalCollision),
            (true, false, _) => new ServerboundMovePlayerPosPacket(
                state.Position.X, state.Position.Y, state.Position.Z,
                state.OnGround, state.HorizontalCollision),
            (false, true, _) => new ServerboundMovePlayerRotPacket(
                state.Yaw, state.Pitch, state.OnGround, state.HorizontalCollision),
            (false, false, _) when services.Version.Version.Protocol <= LegacyMovementCadenceMaxProtocol =>
                new ServerboundMovePlayerStatusPacket(state.OnGround),
            (false, false, true) when services.Wire.CanSendPlay(EntityPackets.Serverbound.MovePlayerStatusOnly) =>
                new ServerboundMovePlayerStatusOnlyPacket(state.OnGround, state.HorizontalCollision),
            (false, false, true) => new ServerboundMovePlayerStatusPacket(state.OnGround),
            _ => null,
        };

        if (packet is null)
            return;

        if (!await send(packet, "move_player").ConfigureAwait(false))
        {
            _positionRequested |= positionRequested;
            return;
        }

        // These are success-dependent records. A failed send must leave the next tick owing the same edge. Position's reminder resets only for a packet that carries position.
        if (moved)
        {
            _lastPosition = state.Position;
            _positionReminder = 0;
        }

        if (rotated)
        {
            _lastYaw = state.Yaw;
            _lastPitch = state.Pitch;
        }

        _lastOnGround = state.OnGround;
        _lastHorizontalCollision = state.HorizontalCollision;
    }

    /// <summary>Publishes one tick of a ride as <c>LocalPlayer.tick</c> does for a passenger: the rotation and, through 1.21.1, the steer input on every tick; from 1.21.2 the input flags when they change. A steered boat reports its paddles before and a steered vehicle its place after them. The sprint follows from 1.19.3. No position or status packet leaves, and the ordinary movement baselines keep their values for the time after the ride.</summary>
    /// <remarks>The ground and collision flags are false. The original client takes them from a fall that it discards when it seats the player again, and the server does not read them from a passenger.</remarks>
    internal async ValueTask ReportRidingAsync(bool sendPosition, Func<object, string, ValueTask<bool>> send)
    {
        ArgumentNullException.ThrowIfNull(send);

        SelfState self = services.State.Self;
        bool steers = services.Wire.CanSendPlay(EntityPackets.Serverbound.SteerVehicle);
        if (Rider.TakeReleasedJump() is { } charge)
            await send(new ServerboundPlayerCommandPacket(self.EntityId, services.Version.Version.Protocol < NoShiftPlayerCommandMinProtocol ? 5 : 3, charge), "player_command:riding_jump").ConfigureAwait(false);

        if (Rider.Paddles is { } paddles)
            await send(paddles, "paddle_boat").ConfigureAwait(false);

        if (!steers)
            await ReportInputAsync(Rider.Input, send).ConfigureAwait(false);

        if (sendPosition)
            await send(new ServerboundMovePlayerRotPacket(Rider.ReportedYaw, self.Pitch, OnGround: false, HorizontalCollision: false), "move_player").ConfigureAwait(false);

        if (steers)
            await send(Rider.Steer(Rider.Input), "player_input").ConfigureAwait(false);

        if (sendPosition && Rider.VehiclePlace is { } place)
            await send(place, "move_vehicle").ConfigureAwait(false);

        if (Rider.Sprints is { } sprints)
            await ReportSprintAsync(sprints, send).ConfigureAwait(false);
    }

    private async ValueTask ReportInputAsync(MovementInput input, Func<object, string, ValueTask<bool>> send)
    {
        int protocol = services.Version.Version.Protocol;

        // Before the shift key moved to player_input it was itself an entity action. Follow the held key, not the engine's crouching collision pose. 1.21.2 to 1.21.5 send both, this one first.
        if (protocol < NoShiftPlayerCommandMinProtocol && input.Sneak != _legacyShift
            && await send(new ServerboundPlayerCommandPacket(services.State.Self.EntityId, input.Sneak ? 0 : 1, 0), "player_command:shift").ConfigureAwait(false))
            _legacyShift = input.Sneak;

        if (protocol >= InputFlagsMinProtocol && services.Wire.CanSendPlay(EntityPackets.Serverbound.PlayerInput))
        {
            if (_inputPrimed && input == _lastInput)
                return;

            bool sent = await send(
                    new ServerboundPlayerInputPacket(
                        input.Forward, input.Back, input.Left, input.Right, input.Jump, input.Sneak, input.Sprint),
                    "player_input")
                .ConfigureAwait(false);
            if (!sent)
                return;
            _lastInput = input;
            _inputPrimed = true;
        }
    }

    private async ValueTask ReportSprintAsync(bool actualSprint, Func<object, string, ValueTask<bool>> send)
    {
        SelfState self = services.State.Self;
        if (actualSprint == self.Sprinting)
            return;

        bool modern = services.Version.Version.Protocol >= NoShiftPlayerCommandMinProtocol;
        bool sent = await send(
                new ServerboundPlayerCommandPacket(
                    self.EntityId,
                    modern
                        ? (actualSprint ? 1 : 2)
                        : (actualSprint ? 3 : 4),
                    0),
                "player_command:sprint")
            .ConfigureAwait(false);
        if (!sent)
            return;
        self.Sprinting = actualSprint;
    }
}
