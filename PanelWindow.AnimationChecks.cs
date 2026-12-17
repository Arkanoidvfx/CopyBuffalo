using System.IO;

namespace ArkCopyBuffer;

partial class PanelWindow
{
    internal static void SelfTestAnimation(string directory, Action<bool, string> check)
    {
        var panel = new PanelWindow(new HistoryStore(Path.Combine(directory, "animation-history.dat")),
            new SymbolCatalog(Path.Combine(directory, "animation-symbols.json")));
        bool animations = Motion.Enabled;
        try
        {
            void Frame(int ms) => panel.AdvanceAnimationFrame(TimeSpan.FromMilliseconds(ms));
            void Open() => panel.AnimateIn(panel.PrepareEntrance());
            Motion.Enabled = true;
            panel.ShowDurationMs = 200;
            Open();
            double start = panel.Root.Opacity;
            Frame(0);
            Frame(0);
            check(start > 0 && start < .01 && panel.Root.Opacity == start && panel.RootScale.ScaleX == EnterScale,
                "animation: repeated Rendering at one timestamp keeps the warmup frame");
            Frame(180);
            double first = panel.Root.Opacity;
            check(first > start && first < .7 && panel.RootScale.ScaleX > EnterScale &&
                panel.RootScale.ScaleX == panel.RootScale.ScaleY && Math.Abs(panel.RootShift.Y) < EnterShift,
                "animation: second frame moves even after a cold start without skipping the entrance");
            Frame(180);
            check(panel.Root.Opacity == first, "animation: duplicate timestamp cannot advance the entrance");
            Frame(340);
            check(panel.Root.Opacity > first && panel.Root.Opacity < .9,
                "animation: a stall on the next frame cannot consume the rest of the fade");
            for (int ms = 356; ms <= 500; ms += 16) Frame(ms);
            check(panel.Root.Opacity == 1 && panel.RootScale.ScaleX == 1 && panel.RootShift.Y == 0 && panel._animationFrame == null,
                "animation: entrance settles exactly and stops rendering");

            int calls = 0;
            panel.WatchFrames(_ => calls++);
            Frame(0);
            Open();
            Frame(60000);
            check(panel.Root.Opacity == start && calls == 0, "animation: reopening discards pending hide and old timestamps");
            Frame(60016);
            check(panel.Root.Opacity > start && calls == 0, "animation: superseded transition never runs");
            panel.StopAnimationFrames();
            double stopped = panel.Root.Opacity;
            Frame(60032);
            check(panel.Root.Opacity == stopped, "animation: cancelled entrance cannot restart during dismissal");

            panel.ShowDurationMs = 0;
            Open();
            check(panel.Root.Opacity == 1 && panel._animationFrame == null, "animation: zero duration skips warmup");
            panel.ShowDurationMs = 200;
            Motion.Enabled = false;
            Open();
            check(panel.Root.Opacity == 1 && panel._animationFrame == null, "animation: disabled motion skips warmup");
            panel.WatchFrames(_ => calls++);
        }
        finally { Motion.Enabled = animations; panel.Close(); }
        check(panel._animationFrame == null, "animation: closing releases the static Rendering subscription");
    }
}
