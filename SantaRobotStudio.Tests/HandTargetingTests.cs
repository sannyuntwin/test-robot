using SantaRobotStudio.Core;

namespace SantaRobotStudio.Tests;

public class HandTargetingTests
{
    private static readonly HandWorkArea Area = new(200, 600, -150, 150, 300, HandOrientation.RightPlusX);
    private static readonly DateTime T0 = new(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);

    private static GestureFrame Frame(HandGesture g, double x, double y, DateTime t, bool hand = true) =>
        new(1, 30, hand, hand ? g : HandGesture.None, g, "Right", 0.95, default, new Vec2(x, y), default, 0.2, [], t);

    /// <summary>Feeds frames at 30 fps for the given time and returns the events seen.</summary>
    private static List<HandTargetEvent> Feed(HandTargetTracker tracker, HandGesture g, double x, double y,
        ref DateTime t, double seconds, bool hand = true)
    {
        var events = new List<HandTargetEvent>();
        for (double s = 0; s < seconds; s += 1 / 30.0)
        {
            t = t.AddSeconds(1 / 30.0);
            var e = tracker.Update(Frame(g, x, y, t, hand), t);
            if (e != HandTargetEvent.None) events.Add(e);
        }
        return events;
    }

    [Fact, Trait(Req.Trait, "SRS-F-19")]
    public void Map_stretches_active_zone_over_the_box()
    {
        var bottomLeft = Area.Map(new Vec2(HandWorkArea.ZoneMargin, 1 - HandWorkArea.ZoneMargin))!.Value;
        var topRight = Area.Map(new Vec2(1 - HandWorkArea.ZoneMargin, HandWorkArea.ZoneMargin))!.Value;
        var centre = Area.Map(new Vec2(0.5, 0.5))!.Value;
        Assert.Equal(200, bottomLeft.X, 6); Assert.Equal(-150, bottomLeft.Y, 6);
        Assert.Equal(600, topRight.X, 6); Assert.Equal(150, topRight.Y, 6);
        Assert.Equal(400, centre.X, 6); Assert.Equal(0, centre.Y, 6);
    }

    [Fact, Trait(Req.Trait, "SRS-S-10")]
    public void Map_returns_null_outside_active_zone_or_for_bad_input()
    {
        Assert.Null(Area.Map(new Vec2(0.05, 0.5)));
        Assert.Null(Area.Map(new Vec2(0.5, 0.95)));
        Assert.Null(Area.Map(new Vec2(double.NaN, 0.5)));
    }

    [Theory, Trait(Req.Trait, "SRS-F-19")]
    [InlineData(HandOrientation.RightPlusX)]
    [InlineData(HandOrientation.RightPlusY)]
    [InlineData(HandOrientation.RightMinusX)]
    [InlineData(HandOrientation.RightMinusY)]
    public void Every_orientation_stays_in_the_box_and_round_trips(HandOrientation o)
    {
        var area = Area with { Orientation = o };
        for (double x = 0.15; x <= 0.85; x += 0.07)
            for (double y = 0.15; y <= 0.85; y += 0.07)
            {
                var p = area.Map(new Vec2(x, y))!.Value;
                Assert.True(area.Contains(p));
                var f = area.ToScreenFraction(p);
                Assert.Equal((x - 0.15) / 0.7, f.X, 6);
                Assert.Equal((1 - y - 0.15) / 0.7, f.Y, 6);
            }
    }

    [Fact, Trait(Req.Trait, "SRS-F-19")]
    public void Right_plus_y_moves_plus_y_when_hand_moves_right()
    {
        var area = Area with { Orientation = HandOrientation.RightPlusY };
        var left = area.Map(new Vec2(0.3, 0.5))!.Value;
        var right = area.Map(new Vec2(0.7, 0.5))!.Value;
        Assert.True(right.Y > left.Y);
        Assert.Equal(left.X, right.X, 6);
    }

    [Theory, Trait(Req.Trait, "SRS-S-10")]
    [InlineData(600, 200, -150, 150, 300)]      // min > max
    [InlineData(200, 210, -150, 150, 300)]      // too small
    [InlineData(-1000, 1000, -150, 150, 300)]   // too large
    [InlineData(200, 600, -150, 150, double.NaN)]
    [InlineData(200, 600, -150, 150, 2500)]
    public void Invalid_work_area_is_rejected(double x0, double x1, double y0, double y1, double z) =>
        Assert.Throws<ArgumentException>(() => new HandWorkArea(x0, x1, y0, y1, z, HandOrientation.RightPlusX).Validate());

    [Fact, Trait(Req.Trait, "SRS-F-19")]
    public void Filter_settles_on_a_still_point_and_reduces_jitter()
    {
        var filter = new OneEuroFilter2D();
        var t = T0;
        RobotXy last = default;
        // Deterministic "hand shake" of ±3 mm.
        double maxStep = 0;
        for (int i = 0; i < 90; i++)
        {
            t = t.AddSeconds(1 / 30.0);
            var noisy = new RobotXy(400 + 3 * Math.Sin(i * 2.3), 3 * Math.Cos(i * 1.7));
            var f = filter.Filter(noisy, t);
            if (i > 30) maxStep = Math.Max(maxStep, f.DistanceTo(last));
            last = f;
        }
        Assert.True(last.DistanceTo(new RobotXy(400, 0)) < 3);
        Assert.True(maxStep < 1.5, $"filtered step {maxStep:F2} mm");
    }

    [Fact, Trait(Req.Trait, "SRS-F-19")]
    public void Pointing_still_locks_the_target_after_the_dwell_time()
    {
        var tracker = new HandTargetTracker(Area);
        var t = T0;
        Assert.Empty(Feed(tracker, HandGesture.Point, 0.5, 0.5, ref t, 0.8));
        Assert.Equal(HandTargetState.Aiming, tracker.State);
        Assert.Contains(HandTargetEvent.Locked, Feed(tracker, HandGesture.Point, 0.5, 0.5, ref t, 0.4));
        Assert.Equal(HandTargetState.Locked, tracker.State);
        Assert.Equal(400, tracker.Target!.Value.X, 1);
    }

    [Fact, Trait(Req.Trait, "SRS-S-10")]
    public void Moving_hand_does_not_lock()
    {
        var tracker = new HandTargetTracker(Area);
        var t = T0;
        for (int i = 0; i < 60; i++)
            Feed(tracker, HandGesture.Point, 0.2 + 0.01 * i, 0.5, ref t, 1 / 30.0);
        Assert.Null(tracker.Target);
    }

    [Fact, Trait(Req.Trait, "SRS-S-10")]
    public void Thumbs_up_requests_one_move_per_lock_and_never_without_a_target()
    {
        var tracker = new HandTargetTracker(Area);
        var t = T0;
        Assert.Empty(Feed(tracker, HandGesture.ThumbsUp, 0.5, 0.5, ref t, 0.5));   // no target yet

        Feed(tracker, HandGesture.Point, 0.5, 0.5, ref t, 1.3);
        var events = Feed(tracker, HandGesture.ThumbsUp, 0.5, 0.5, ref t, 1.0);
        Assert.Equal([HandTargetEvent.MoveRequested], events);                     // once, not every frame
        Feed(tracker, HandGesture.Unknown, 0.5, 0.5, ref t, 0.2);
        Assert.Empty(Feed(tracker, HandGesture.ThumbsUp, 0.5, 0.5, ref t, 0.5));   // still once
    }

    [Theory, Trait(Req.Trait, "SRS-S-10")]
    [InlineData(true)]   // fist
    [InlineData(false)]  // hand out of view
    public void Fist_or_lost_hand_clears_the_target(bool fist)
    {
        var tracker = new HandTargetTracker(Area);
        var t = T0;
        Feed(tracker, HandGesture.Point, 0.5, 0.5, ref t, 1.3);
        Assert.NotNull(tracker.Target);
        var events = Feed(tracker, HandGesture.Fist, 0.5, 0.5, ref t, 0.1, hand: fist);
        Assert.Contains(HandTargetEvent.Cleared, events);
        Assert.Null(tracker.Target);
        Assert.Empty(Feed(tracker, HandGesture.ThumbsUp, 0.5, 0.5, ref t, 0.5));
    }

    [Fact, Trait(Req.Trait, "SRS-S-10")]
    public void Stale_frame_counts_as_no_hand()
    {
        var tracker = new HandTargetTracker(Area);
        var t = T0;
        Feed(tracker, HandGesture.Point, 0.5, 0.5, ref t, 1.3);
        var old = Frame(HandGesture.ThumbsUp, 0.5, 0.5, t);
        Assert.Equal(HandTargetEvent.Cleared, tracker.Update(old, t.AddSeconds(1)));
        Assert.Equal(HandTargetState.NoHand, tracker.State);
    }

    [Fact, Trait(Req.Trait, "SRS-F-19")]
    public void Pointing_elsewhere_and_holding_moves_the_lock()
    {
        var tracker = new HandTargetTracker(Area);
        var t = T0;
        Feed(tracker, HandGesture.Point, 0.3, 0.5, ref t, 1.3);
        var first = tracker.Target!.Value;
        Feed(tracker, HandGesture.Point, 0.7, 0.5, ref t, 2.0);
        Assert.True(tracker.Target!.Value.X > first.X + 100);
    }
}
