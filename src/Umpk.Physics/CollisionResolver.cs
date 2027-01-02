using Umpk.Game.Blocks;
using Umpk.Game.World;
using Umpk.Geometry;

namespace Umpk.Physics;

/// <summary>AABB collision detection against the block world plus optional entity colliders. It preserves vanilla's axis order and its exact test for a blocked axis, and takes an <see cref="IPhysicsWorldView"/> seam and reusable <see cref="ColliderBuffer"/>s, so that the steady-state tick allocates nothing.</summary>
internal static class CollisionResolver
{
    /// <summary>Resolves <paramref name="movement"/> with full collision detection including step-up. <paramref name="colliders"/> and <paramref name="stepColliders"/> are scratch buffers owned by the caller.</summary>
    /// <remarks><paramref name="body"/> carries the entity half of <c>collision-context construction</c> that any shape in the game actually reads - the sneak key, the fall distance and whether the body may walk on powder snow. Together with the box's own <c>MinY</c> it is all of it; see <see cref="BodyCollisionContext"/>, <see cref="ScaffoldingCollision"/> and <see cref="PowderSnowCollision"/>.</remarks>
    public static Vec3d Collide(
        IPhysicsWorldView world,
        in Aabb entityBox,
        Vec3d movement,
        bool onGround,
        in BodyCollisionContext body,
        float maxUpStep,
        StepRule stepRule,
        ColliderBuffer colliders,
        ColliderBuffer stepColliders)
    {
        if (movement.LengthSqr() == 0.0)
            return movement;

        double entityBottom = entityBox.MinY;
        CollectColliders(world, entityBox.ExpandTowards(movement), entityBottom, in body, colliders);
        Vec3d resolved = CollideWithShapes(movement, entityBox, colliders);

        bool blockedX = movement.X != resolved.X;
        bool blockedZ = movement.Z != resolved.Z;
        bool blockedY = movement.Y != resolved.Y;
        bool hitGroundDuringMove = blockedY && movement.Y < 0.0;

        if (maxUpStep > 0.0f && (hitGroundDuringMove || onGround) && (blockedX || blockedZ))
        {
            if (stepRule != StepRule.LowestHeight)
                return StepByLift(world, entityBox, movement, resolved, in body, maxUpStep, stepRule, stepColliders);

            Aabb stepBase = hitGroundDuringMove ? entityBox.Move(0, resolved.Y, 0) : entityBox;
            Aabb expanded = stepBase.ExpandTowards(movement.X, maxUpStep, movement.Z)
                .ExpandTowards(0, hitGroundDuringMove ? 0 : -PhysicsConstants.BlockedAxisEpsilon, 0);

            CollectColliders(world, expanded, entityBottom, in body, stepColliders);

            Span<float> heights = stackalloc float[StepHeightCap];
            int heightCount = CollectCandidateStepHeights(stepBase, stepColliders, maxUpStep, (float)resolved.Y, heights);

            for (int i = 0; i < heightCount; i++)
            {
                var stepMovement = new Vec3d(movement.X, heights[i], movement.Z);
                Vec3d stepResolved = CollideWithShapes(stepMovement, stepBase, stepColliders);

                if (stepResolved.HorizontalDistanceSqr() > resolved.HorizontalDistanceSqr())
                {
                    double yOffset = entityBox.MinY - stepBase.MinY;
                    return stepResolved.Subtract(0, yOffset, 0);
                }
            }
        }

        return resolved;
    }

    /// <summary>Goes up as far as a step allows, along, and down again. The way up stops under a ceiling above the body, or if that gets farther, under a ceiling above the whole way.</summary>
    private static Vec3d StepByLift(
        IPhysicsWorldView world, in Aabb entityBox, Vec3d movement, Vec3d resolved, in BodyCollisionContext body, float maxUpStep, StepRule rule, ColliderBuffer colliders)
    {
        var along = new Vec3d(movement.X, 0.0, movement.Z);
        var up = new Vec3d(0.0, maxUpStep, 0.0);
        CollectColliders(world, entityBox.ExpandTowards(movement.X, maxUpStep, movement.Z), entityBox.MinY, in body, colliders);

        Vec3d step = CollideWithShapes(along.Add(up), entityBox, colliders);
        Vec3d lift = CollideWithShapes(up, entityBox.ExpandTowards(along), colliders);
        Vec3d under = CollideWithShapes(along, entityBox.Move(lift), colliders).Add(lift);
        if (under.HorizontalDistanceSqr() > step.HorizontalDistanceSqr())
            step = under;

        if (step.HorizontalDistanceSqr() <= resolved.HorizontalDistanceSqr())
            return resolved;

        var down = new Vec3d(0.0, (rule == StepRule.LiftThenMove ? movement.Y : 0.0) - step.Y, 0.0);
        Aabb raised = entityBox.Move(step);
        CollectColliders(world, raised.ExpandTowards(down), entityBox.MinY, in body, colliders);
        return step.Add(CollideWithShapes(down, raised, colliders));
    }

    private const int StepHeightCap = 256;

    private static Vec3d CollideWithShapes(Vec3d movement, in Aabb entityBox, ColliderBuffer colliders)
    {
        if (colliders.Count == 0)
            return movement;

        Vec3d accumulated = Vec3d.Zero;
        (int a0, int a1, int a2) = GetAxisStepOrder(movement);
        accumulated = ResolveAxis(a0, movement, entityBox, colliders, accumulated);
        accumulated = ResolveAxis(a1, movement, entityBox, colliders, accumulated);
        accumulated = ResolveAxis(a2, movement, entityBox, colliders, accumulated);
        return accumulated;
    }

    private static Vec3d ResolveAxis(int axis, Vec3d movement, in Aabb entityBox, ColliderBuffer colliders, Vec3d accumulated)
    {
        double dist = movement.Get(axis);
        if (dist == 0.0)
            return accumulated;

        double resolved = CollideAxis(axis, entityBox.Move(accumulated), colliders, dist);
        return accumulated.With(axis, resolved);
    }

    /// <summary>Resolves Y first, then the larger horizontal axis, then the smaller.</summary>
    private static (int, int, int) GetAxisStepOrder(Vec3d movement) =>
        Math.Abs(movement.X) < Math.Abs(movement.Z)
            ? (1, 2, 0)   // Y Z X
            : (1, 0, 2);  // Y X Z

    private static double CollideAxis(int axis, Aabb entityBox, ColliderBuffer colliders, double movement)
    {
        for (int i = 0; i < colliders.Count; i++)
        {
            if (Math.Abs(movement) < PhysicsConstants.CollisionEpsilon)
                return 0.0;

            movement = entityBox.Collide(axis, colliders[i], movement);
        }

        return movement;
    }

    /// <summary>Collects all block and entity collision boxes overlapping <paramref name="searchBox"/> into <paramref name="result"/>.</summary>
    public static void CollectColliders(
        IPhysicsWorldView world, in Aabb searchBox, double entityBottom, in BodyCollisionContext body, ColliderBuffer result)
    {
        result.Clear();
        CollectBlockColliders(world, searchBox, entityBottom, in body, result, stopAfterFirst: false);
        world.CollectEntityColliders(searchBox, result);
        if (body is { Border: { } mover, SourcePosition: { } source } && world.Border is { } border)
            BorderCollision.AppendTo(result, border, in mover, source, searchBox);
    }

    private static void CollectBlockColliders(
        IPhysicsWorldView world, in Aabb searchBox, double entityBottom, in BodyCollisionContext body, ColliderBuffer result, bool stopAfterFirst)
    {
        int minBX = (int)Math.Floor(searchBox.MinX - PhysicsConstants.CollisionEpsilon) - 1;
        int maxBX = (int)Math.Floor(searchBox.MaxX + PhysicsConstants.CollisionEpsilon) + 1;
        int minBY = (int)Math.Floor(searchBox.MinY - PhysicsConstants.CollisionEpsilon) - 1;
        int maxBY = (int)Math.Floor(searchBox.MaxY + PhysicsConstants.CollisionEpsilon) + 1;
        int minBZ = (int)Math.Floor(searchBox.MinZ - PhysicsConstants.CollisionEpsilon) - 1;
        int maxBZ = (int)Math.Floor(searchBox.MaxZ + PhysicsConstants.CollisionEpsilon) + 1;

        WorldBorderState? stoneBorder = body.Border is { Rule: BorderRule.StoneCells } ? world.Border : null;
        bool stoneCells = BorderCollision.HasStoneCells(stoneBorder, in body);

        for (int bx = minBX; bx <= maxBX; bx++)
        {
            for (int bz = minBZ; bz <= maxBZ; bz++)
            {
                bool beyond = stoneCells && BorderCollision.IsBeyond(stoneBorder!, bx, bz);
                for (int by = minBY; by <= maxBY; by++)
                {
                    if (beyond)
                    {
                        var stone = new Aabb(bx, by, bz, bx + 1.0, by + 1.0, bz + 1.0);
                        if (!stone.Intersects(searchBox))
                            continue;

                        result.Add(stone);
                        if (stopAfterFirst)
                            return;
                    }

                    else if (CollectCellColliders(world, new BlockPos(bx, by, bz), searchBox, entityBottom, in body, result, stopAfterFirst) && stopAfterFirst)
                        return;

                }
            }
        }

    }

    /// <summary>Collects the collision boxes of one cell that overlap <paramref name="searchBox"/> and returns whether there is any.</summary>
    private static bool CollectCellColliders(
        IPhysicsWorldView world, BlockPos pos, in Aabb searchBox, double entityBottom, in BodyCollisionContext body, ColliderBuffer result, bool stopAfterFirst)
    {
        BlockState block = world.GetBlock(pos);
        if (body.StandsOnLava && LavaCollision.SurfaceOf(world, block, pos, entityBottom) is { } surface)
        {
            if (!surface.Intersects(searchBox))
                return false;

            result.Add(surface);
            return true;
        }

        if (world.CollisionQueryEra != BlockCollisionQueryEra.BoundingBoxes && world.GetCollisionGrid(block) is { } grid)
        {
            Vec3d offset = grid.OffsetAt(pos);
            if (!VoxelCollisionQuery.Intersects(grid, pos, searchBox, world.CollisionQueryEra, offset))
                return false;

            foreach (Aabb box in grid.Boxes)
                result.Add(box.Move(offset).Move(pos.X, pos.Y, pos.Z));
            foreach (double plane in grid.YCoordinates)
                result.AddPlane(plane + pos.Y);
            return true;
        }

        // The two context-dependent shapes in the game, chained. Each is a no-op for the other's block and for every other block, and each bails on a flag read before it ever touches a registry path; the order between them is therefore free.
        ReadOnlySpan<Aabb> shapes = ScaffoldingCollision.ShapesFor(
            block, world.GetCollisionShapes(block), pos.Y, entityBottom, body.Descending);
        shapes = PowderSnowCollision.ShapesFor(block, shapes, pos.Y, entityBottom, in body);

        // The third position-dependent shape rule, and the only one that is a TRANSLATION rather than a substitution, which is why it composes into the move below instead of replacing the span. `shape behavior` and `shape behavior` both end in `shape.move(state.getOffset(pos))`; the shape table cannot carry it, because the table is keyed on the STATE and the offset is a hash of the POSITION. Treating it as a constant can make the client enter space that the server considers occupied.
        Vec3d shapeOffset = BlockShapeOffset.For(block, pos);

        bool any = false;
        for (int s = 0; s < shapes.Length; s++)
        {
            Aabb worldShape = shapes[s].Move(shapeOffset).Move(pos.X, pos.Y, pos.Z);
            if (worldShape.Intersects(searchBox))
            {
                result.Add(worldShape);
                any = true;
                if (stopAfterFirst)
                    return true;
            }

        }
        return any;
    }

    /// <summary>Of the blocks whose collision shape overlaps <paramref name="box"/>, returns the one whose centre is nearest to <paramref name="feet"/>, or null. Of two at the same distance the later position in Y, Z, X order wins.</summary>
    public static BlockPos? FindSupportingBlock(
        IPhysicsWorldView world, in Aabb box, Vec3d feet, double entityBottom, in BodyCollisionContext body, ColliderBuffer scratch)
    {
        BlockPos? best = null;
        double bestDistance = double.MaxValue;
        int maxX = (int)Math.Floor(box.MaxX);
        int maxY = (int)Math.Floor(box.MaxY);
        int maxZ = (int)Math.Floor(box.MaxZ);

        // Fences and walls reach half a block into the cell above them, so the scan starts one cell lower.
        for (int y = (int)Math.Floor(box.MinY) - 1; y <= maxY; y++)
            for (int z = (int)Math.Floor(box.MinZ); z <= maxZ; z++)
                for (int x = (int)Math.Floor(box.MinX); x <= maxX; x++)
                {
                    var pos = new BlockPos(x, y, z);
                    double dx = x + 0.5 - feet.X;
                    double dy = y + 0.5 - feet.Y;
                    double dz = z + 0.5 - feet.Z;
                    double distance = dx * dx + dy * dy + dz * dz;
                    if (distance > bestDistance)
                        continue;

                    scratch.Clear();
                    if (!CollectCellColliders(world, pos, box, entityBottom, in body, scratch, stopAfterFirst: true))
                        continue;

                    best = pos;
                    bestDistance = distance;
                }

        return best;
    }

    private static int CollectCandidateStepHeights(
        in Aabb stepBase,
        ColliderBuffer colliders,
        float maxUpStep,
        float currentY,
        Span<float> into)
    {
        int count = 0;
        for (int i = 0; i < colliders.Count; i++)
        {
            AddHeight(colliders[i].MinY, in stepBase, into);
            AddHeight(colliders[i].MaxY, in stepBase, into);
        }

        foreach (double plane in colliders.Planes)
            AddHeight(plane, in stepBase, into);

        void AddHeight(double edge, in Aabb stepBase, Span<float> into)
        {
            float h = (float)(edge - stepBase.MinY);
            if (h >= 0F && h != currentY && h <= maxUpStep && count < into.Length && !ContainsHeight(into, count, h))
                into[count++] = h;
        }

        // No fallback is allowed when nothing qualifies: an empty candidate set performs no step-up. Manufacturing maxUpStep here can lift a player into a full block at flush contact.
        if (count == 0)
            return 0;

        // Vanilla uses a FloatArraySet then unstableSort (ascending). Insertion-sort in place.
        for (int i = 1; i < count; i++)
        {
            float key = into[i];
            int j = i - 1;
            while (j >= 0 && into[j] > key)
            {
                into[j + 1] = into[j];
                j--;
            }

            into[j + 1] = key;
        }

        return count;
    }

    private static bool ContainsHeight(Span<float> buffer, int count, float value)
    {
        for (int i = 0; i < count; i++)
            if (buffer[i] == value)
                return true;

        return false;
    }

    /// <summary>Tests blocks, hard entity colliders and the source's border in native short-circuit order. Block shape and body-context rules are shared with <see cref="Collide"/>.</summary>
    public static bool NoCollision(
        IPhysicsWorldView world, in Aabb box, double entityBottom, in BodyCollisionContext body, ColliderBuffer scratch)
    {
        scratch.Clear();
        CollectBlockColliders(world, box, entityBottom, in body, scratch, stopAfterFirst: true);
        if (scratch.Count != 0)
            return false;

        world.CollectEntityColliders(box, scratch);
        if (scratch.Count != 0)
            return false;

        if (body.SourcePosition is not { } source)
            return true;

        return body.Border is { } mover && world.Border is { } border
            ? !BorderCollision.Blocks(border, in mover, source, box)
            : !world.CollidesWithBorder(box, source);
    }
}
