using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using Canvas = Android.Graphics.Canvas;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using Path = Android.Graphics.Path;
using View = Android.Views.View;

namespace SmallSteps.Mobile;

/// <summary>
/// What shows while the app starts: the ensō with its name, once, in one place, from the activity's first frame until the
/// app has drawn its first screen. Android's own launch picture is left empty (style EnsoLaunch): phones draw it at
/// sizes of their own, so it looked like a second, smaller ensō before this one.
/// </summary>
internal static class LaunchScreen
{
    private const int Look = 100;      // ms between looks at the page
    private const int GiveUp = 20_000; // the page then says itself that starting takes too long

    private static WeakReference<Android.Webkit.WebView>? _web;

    /// <summary>The page the app draws in.</summary>
    public static void Watch(Android.Webkit.WebView web) => _web = new(web);

    public static void Show(Activity activity)
    {
        if (activity.Window?.DecorView is not ViewGroup window)
            return;
        var view = new EnsoView(activity);
        window.AddView(view, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        LookAgain(view, SystemClock.UptimeMillis() + GiveUp);
    }

    private static void LookAgain(View view, long until) => view.PostDelayed(() =>
    {
        if (SystemClock.UptimeMillis() > until)
        {
            Hide(view);
            return;
        }
        if (_web is null || !_web.TryGetTarget(out var web))
        {
            LookAgain(view, until);
            return;
        }
        // a screen is drawn inside the layout, or the app says what went wrong
        web.EvaluateJavascript("!!document.querySelector('#app main.screen > *, #app .app-error')", new Answer(drawn =>
        {
            if (drawn)
                Hide(view);
            else
                LookAgain(view, until);
        }));
    }, Look);

    private static void Hide(View view) =>
        view.Animate()!.Alpha(0)!.SetStartDelay(80)!.SetDuration(220)!.WithEndAction(new Java.Lang.Runnable(() =>
            (view.Parent as ViewGroup)?.RemoveView(view)))!.Start();

    private sealed class Answer(Action<bool> done) : Java.Lang.Object, Android.Webkit.IValueCallback
    {
        public void OnReceiveValue(Java.Lang.Object? value) => done(value?.ToString() == "true");
    }

    /// <summary>The ensō in the exact middle, the name and the tagline under it, on black.</summary>
    private sealed class EnsoView : View
    {
        private readonly Path _enso;
        private readonly Paint _ink = new(PaintFlags.AntiAlias) { Color = Color.White };
        private readonly Paint _name = new(PaintFlags.AntiAlias) { Color = Color.White, TextAlign = Paint.Align.Center };
        private readonly Paint _line = new(PaintFlags.AntiAlias) { Color = Color.ParseColor("#A1A1A6"), TextAlign = Paint.Align.Center };
        private readonly float _dp;

        public EnsoView(Context context) : base(context)
        {
            _enso = AndroidX.Core.Graphics.PathParser.CreatePathFromPathData(SmallSteps.UI.Components.EnsoBrush.Ink) ?? new Path();
            _dp = context.Resources?.DisplayMetrics?.Density ?? 1;
            _name.SetTypeface(Typeface.DefaultBold);
            _name.TextSize = 26 * _dp;
            _line.TextSize = 14 * _dp;
            SetBackgroundColor(Color.Black);
            ImportantForAccessibility = ImportantForAccessibility.No; // the page under it says "Loading Ensō"
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            float cx = Width / 2f, cy = Height / 2f, scale = 96 * _dp / 400f; // the drawing is 400 wide round (256, 256)
            canvas.Save();
            canvas.Translate(cx, cy);
            canvas.Scale(scale, scale);
            canvas.Translate(-256, -256);
            canvas.DrawPath(_enso, _ink);
            canvas.Restore();
            canvas.DrawText("Ensō", cx, cy + 82 * _dp, _name);
            canvas.DrawText("Small steps, full circle.", cx, cy + 110 * _dp, _line);
        }
    }
}
