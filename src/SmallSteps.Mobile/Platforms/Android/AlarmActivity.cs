using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Graphics.Drawables.Shapes;
using Android.OS;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Android.Widget;
using SmallSteps.Core;
using SmallSteps.UI.Services;
using Application = Android.App.Application;
using Canvas = Android.Graphics.Canvas;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using Path = Android.Graphics.Path;
using RectF = Android.Graphics.RectF;
using ShapeDrawable = Android.Graphics.Drawables.ShapeDrawable;
using View = Android.Views.View;

namespace SmallSteps.Mobile;

/// <summary>
/// The full-screen alarm, shaped like an incoming call: slide the habit's icon right for "I will", left for
/// "Not today", or tap a "Remind me in" time. It is Android's own screen, not the app's web view, so it shows at once
/// (no logo, no loading), in a task of its own: answering goes back to whatever was open (another app, the lock
/// screen) and leaves no Ensō card in Recent apps. Always dark; Fuji (wisteria) purple only on the rings and "I will".
/// </summary>
[Register("com.rahgulkrishna.enso.AlarmActivity")]
public sealed class AlarmActivity : Activity
{
    private static readonly Color White = Color.ParseColor("#F5F5F7");
    private static readonly Color Gray = Color.ParseColor("#8E8E93");
    private static readonly Color Silver = Color.ParseColor("#D1D1D6");
    private static readonly Color Card = Color.ParseColor("#1C1C1E");
    private static readonly Color Fuji = Color.ParseColor("#8B81C3");
    private static readonly Color FujiText = Color.ParseColor("#A59ACA");
    private static readonly Color Tile = Color.ParseColor("#25213F");
    private static readonly Color TileIcon = Color.ParseColor("#C3BCE6");

    private static AlarmActivity? _shown;

    private readonly Handler _clock = new(Looper.MainLooper!);
    private Java.Lang.Runnable? _tick;
    private string? _habitId;
    private Habit? _habit;
    private TextView? _now;
    private TextView? _when;
    private bool _left;

    /// <summary>Opens the alarm screen for this habit.</summary>
    internal static Intent IntentFor(string habitId) =>
        new Intent(Application.Context, typeof(AlarmActivity))
            .SetAction("com.rahgulkrishna.enso.ALARM." + habitId) // one per habit, so Android doesn't merge them
            .PutExtra(AndroidPhoneAlarms.ExtraHabit, habitId)
            .AddFlags(ActivityFlags.NewTask);

    /// <summary>Closes the screen if it shows this habit: answered in the notification, or it stopped ringing.</summary>
    internal static void Close(string habitId)
    {
        if (_shown is { } shown && shown._habitId == habitId)
            shown.RunOnUiThread(shown.Leave);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        ShowOverLockScreen();
        if (!Show(Intent))
            Leave();
    }

    /// <summary>Another alarm while this one shows: the newest one is shown (the other's notification stays).</summary>
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Show(intent);
    }

    protected override void OnResume()
    {
        base.OnResume();
        _tick ??= new Java.Lang.Runnable(Tick);
        _clock.RemoveCallbacks(_tick);
        _clock.PostDelayed(_tick, 15_000);
    }

    protected override void OnPause()
    {
        if (_tick is not null)
            _clock.RemoveCallbacks(_tick);
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        if (_shown == this)
            _shown = null;
        base.OnDestroy();
    }

    /// <summary>While it rings, Back does nothing (as in the Clock app): answer, snooze, or let it ring out.</summary>
#pragma warning disable CS0672, CS0618, CA1422 // still called while the app doesn't opt in to Android's back gestures
    public override void OnBackPressed()
    {
        if (_habitId is not null && AlarmSound.IsRinging)
            return;
        Leave();
    }
#pragma warning restore CS0672, CS0618, CA1422

    private void ShowOverLockScreen()
    {
#pragma warning disable CA1422, CS0618 // the flags are the only way before Android 8.1
        if (OperatingSystem.IsAndroidVersionAtLeast(27))
        {
            SetShowWhenLocked(true);
            SetTurnScreenOn(true);
        }
        else
            Window?.AddFlags(WindowManagerFlags.ShowWhenLocked | WindowManagerFlags.TurnScreenOn);
#pragma warning restore CA1422, CS0618
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
    }

    private bool Show(Intent? intent)
    {
        var id = intent?.GetStringExtra(AndroidPhoneAlarms.ExtraHabit);
        if (string.IsNullOrEmpty(id))
            return false;
        var book = AndroidPhoneAlarms.Load();
        var habit = id == AlarmText.TestId ? AlarmText.TestHabit(alarm: true) : book.Find(id);
        if (habit is null)
        {
            AndroidPhoneAlarms.Log($"alarm screen for a deleted habit ({id}): closed");
            AndroidPhoneAlarms.Instance.Stop(id);
            return false;
        }
        _habitId = id;
        _habit = habit;
        _shown = this;
        _left = false;
        var page = Build(habit, book.Streaks.GetValueOrDefault(id));
        SetContentView(page);
        page.Post(() => AndroidPhoneAlarms.Log($"alarm screen shown for {habit.Name}{AndroidPhoneAlarms.SinceRang(id)}"));
        return true;
    }

    private void Tick()
    {
        if (_habit is { } habit)
        {
            var now = DateTime.Now;
            if (_now is not null)
                _now.Text = AlarmText.Clock(TimeOnly.FromDateTime(now));
            if (_when is not null)
                _when.Text = AlarmText.When(habit.Reminder ?? TimeOnly.FromDateTime(now), now);
        }
        if (_tick is not null)
            _clock.PostDelayed(_tick, 15_000);
    }

    // ---------- answers ----------

    private void Answer(bool will)
    {
        if (_habitId is { } id && !_left)
            AndroidPhoneAlarms.Instance.Answer(id, will);
        Leave();
    }

    private void Snooze(int minutes)
    {
        if (_habitId is { } id && !_left)
            AndroidPhoneAlarms.Instance.Snooze(id, minutes);
        Leave();
    }

    /// <summary>Closes the screen and its task: back to the other app or the lock screen, nothing in Recent apps.</summary>
    private void Leave()
    {
        if (_left)
            return;
        _left = true;
        if (_shown == this)
            _shown = null;
        FinishAndRemoveTask();
    }

    // ---------- the screen ----------

    private int Dp(float dp) => Dp(this, dp);

    private static int Dp(Context context, float dp) => (int)Math.Round(dp * context.Resources!.DisplayMetrics!.Density);

    private View Build(Habit habit, int streak)
    {
        var now = DateTime.Now;
        var page = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        page.SetGravity(GravityFlags.CenterHorizontal);
        page.SetPadding(Dp(20), Dp(56), Dp(20), Dp(40));

        _now = Text(this, AlarmText.Clock(TimeOnly.FromDateTime(now)), 44, White, "sans-serif-light");
        page.AddView(_now, Wrap());
        _when = Text(this, AlarmText.When(habit.Reminder ?? TimeOnly.FromDateTime(now), now), 13, Gray);
        page.AddView(_when, Wrap(top: 4));

        var icon = IconPaths(habit.Icon);
        page.AddView(new RingsView(this, icon), new LinearLayout.LayoutParams(Dp(168), Dp(168)) { TopMargin = Dp(44) });
        page.AddView(Text(this, AlarmText.Title(habit.Name), 20, White, "sans-serif-medium"), Wrap(top: 22));
        if (AlarmText.Detail(habit.Note, streak) is { Length: > 0 } detail)
            page.AddView(Text(this, detail, 13, Gray), Wrap(top: 4));

        page.AddView(new View(this), new LinearLayout.LayoutParams(1, 0, 1f)); // the space between

        var track = new SlideTrack(this, icon, () => Answer(will: true), () => Answer(will: false));
        page.AddView(track, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(80)));

        var later = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        later.SetGravity(GravityFlags.CenterVertical);
        later.AddView(Text(this, "zᶻ", 13, Fuji, "sans-serif-medium"));
        var laterText = Text(this, "Remind me in", 13, Gray);
        later.AddView(laterText, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = Dp(6) });
        page.AddView(later, Wrap(top: 24));

        var chips = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        foreach (var minutes in AlarmText.SnoozeMinutes)
        {
            var chip = Text(this, $"{minutes} min", 14, Silver);
            chip.Background = Rounded(Card, Dp(24));
            chip.SetPadding(0, Dp(14), 0, Dp(14));
            chip.Clickable = true;
            chip.Click += (_, _) => Snooze(minutes);
            chips.AddView(chip, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(5), RightMargin = Dp(5) });
        }
        page.AddView(chips, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(10) });

        // the page keeps clear of the status and navigation bars
        var root = new FrameLayout(this);
        root.SetFitsSystemWindows(true);
        root.SetBackgroundColor(Color.Black);
        root.AddView(page, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        return root;
    }

    private LinearLayout.LayoutParams Wrap(int top = 0) =>
        new(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(top) };

    private static TextView Text(Context context, string text, float sp, Color color, string? font = null)
    {
        var view = new TextView(context) { Text = text, Gravity = GravityFlags.Center };
        view.SetTextSize(ComplexUnitType.Sp, sp);
        view.SetTextColor(color);
        if (font is not null)
            view.Typeface = Typeface.Create(font, TypefaceStyle.Normal);
        return view;
    }

    private static ShapeDrawable Rounded(Color color, float radius)
    {
        var shape = new ShapeDrawable(new RoundRectShape(new[] { radius, radius, radius, radius, radius, radius, radius, radius }, null, null));
        shape.Paint!.Color = color;
        return shape;
    }

    /// <summary>The habit's icon, from the same shapes the app draws (24 × 24).</summary>
    private static IReadOnlyList<Path> IconPaths(string icon)
    {
        var paths = new List<Path>();
        foreach (var data in IconShapes.Of(icon))
        {
            try
            {
                if (AndroidX.Core.Graphics.PathParser.CreatePathFromPathData(data) is { } path)
                    paths.Add(path);
            }
            catch (Exception)
            {
                // a shape that can't be read is left out
            }
        }
        return paths;
    }

    private static void DrawIcon(Canvas canvas, IReadOnlyList<Path> icon, float cx, float cy, float size, float stroke, Paint paint)
    {
        canvas.Save();
        canvas.Translate(cx - size / 2, cy - size / 2);
        canvas.Scale(size / 24f, size / 24f);
        paint.StrokeWidth = stroke;
        foreach (var path in icon)
            canvas.DrawPath(path, paint);
        canvas.Restore();
    }

    private static Paint Line(Color color)
    {
        var paint = new Paint(PaintFlags.AntiAlias) { Color = color };
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeCap = Paint.Cap.Round;
        paint.StrokeJoin = Paint.Join.Round;
        return paint;
    }

    /// <summary>The phone's "Remove animations" setting is off.</summary>
    private static bool Moving(Context context) =>
        Android.Provider.Settings.Global.GetFloat(context.ContentResolver, Android.Provider.Settings.Global.AnimatorDurationScale, 1f) > 0;

    /// <summary>Three purple rings that keep spreading out around the habit's icon, like a ringing phone.</summary>
    private sealed class RingsView : View
    {
        private readonly IReadOnlyList<Path> _icon;
        private readonly Paint _ring = Line(Fuji);
        private readonly Paint _tile = new(PaintFlags.AntiAlias) { Color = Tile };
        private readonly Paint _iconPaint = Line(TileIcon);
        private readonly bool _moving;

        public RingsView(Context context, IReadOnlyList<Path> icon) : base(context)
        {
            _icon = icon;
            _ring.StrokeWidth = Dp(context, 2);
            _moving = Moving(context);
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            float cx = Width / 2f, cy = Height / 2f;
            var radius = Math.Min(Width, Height) / 2f / 1.25f - _ring.StrokeWidth;
            var phase = _moving ? SystemClock.UptimeMillis() % 2400 / 2400f : 0.4f;
            for (var i = 0; i < 3; i++)
            {
                var p = (phase + i / 3f) % 1f;
                var eased = 1 - (1 - p) * (1 - p) * (1 - p);
                _ring.Alpha = (int)(255 * 0.85f * (1 - eased));
                canvas.DrawCircle(cx, cy, radius * (0.55f + 0.7f * eased), _ring);
            }
            canvas.DrawCircle(cx, cy, Dp(Context!, 42), _tile);
            DrawIcon(canvas, _icon, cx, cy, Dp(Context!, 38), 1.75f, _iconPaint);
            if (_moving)
                PostInvalidateOnAnimation();
        }
    }

    /// <summary>The white knob with the habit's icon, slid along the track.</summary>
    private sealed class KnobView : View
    {
        private readonly IReadOnlyList<Path> _icon;
        private readonly Paint _disc = new(PaintFlags.AntiAlias) { Color = White };
        private readonly Paint _line = Line(Color.Black);

        public KnobView(Context context, IReadOnlyList<Path> icon) : base(context)
        {
            _icon = icon;
            ContentDescription = $"Slide right for {AlarmText.Will}, left for {AlarmText.NotToday}";
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            canvas.DrawCircle(Width / 2f, Height / 2f, Math.Min(Width, Height) / 2f, _disc);
            DrawIcon(canvas, _icon, Width / 2f, Height / 2f, Dp(Context!, 26), 2f, _line);
        }
    }

    /// <summary>
    /// The slider: drag the knob right for "I will" or left for "Not today" (or tap either word). A short slide springs
    /// back. Resting, the knob sways a little, and the "I will" side glows purple; sliding fills that side's colour.
    /// </summary>
    private sealed class SlideTrack : FrameLayout
    {
        private readonly KnobView _knob;
        private readonly Action _onWill;
        private readonly Action _onNotToday;
        private readonly float _threshold;
        private readonly float _slop;
        private readonly bool _moving;
        private readonly Paint _track = new(PaintFlags.AntiAlias) { Color = Card };
        private readonly Paint _fill = new(PaintFlags.AntiAlias);
        private readonly RectF _bounds = new();
        private float _startX;
        private float _dx;
        private float _shownDx = float.NaN;
        private bool _dragging;
        private bool _answered;

        public SlideTrack(Context context, IReadOnlyList<Path> icon, Action onWill, Action onNotToday) : base(context)
        {
            _onWill = onWill;
            _onNotToday = onNotToday;
            _threshold = Dp(context, 80);
            _slop = ViewConfiguration.Get(context)?.ScaledTouchSlop ?? Dp(context, 8);
            _moving = Moving(context);
            SetWillNotDraw(false);

            var no = Text(context, "‹ " + AlarmText.NotToday, 15, Gray);
            no.SetPadding(Dp(context, 24), 0, Dp(context, 24), 0);
            no.Clickable = true;
            no.Click += (_, _) => Answer(will: false);
            AddView(no, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.MatchParent,
                GravityFlags.Start | GravityFlags.CenterVertical));

            var yes = Text(context, AlarmText.Will + " ›", 15, FujiText, "sans-serif-medium");
            yes.SetPadding(Dp(context, 24), 0, Dp(context, 24), 0);
            yes.Clickable = true;
            yes.Click += (_, _) => Answer(will: true);
            AddView(yes, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.MatchParent,
                GravityFlags.End | GravityFlags.CenterVertical));

            _knob = new KnobView(context, icon);
            AddView(_knob, new FrameLayout.LayoutParams(Dp(context, 64), Dp(context, 64), GravityFlags.Center));
        }

        private float MaxSlide => Math.Max(0, Math.Min(Dp(Context!, 140), Width / 2f - Dp(Context!, 40)));

        private void Answer(bool will)
        {
            if (_answered)
                return;
            _answered = true;
            PerformHapticFeedback(FeedbackConstants.VirtualKey);
            (will ? _onWill : _onNotToday)();
        }

        public override bool OnInterceptTouchEvent(MotionEvent? e)
        {
            if (e is null || _answered)
                return false;
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    _startX = e.GetX();
                    _dragging = false;
                    return false;
                case MotionEventActions.Move when Math.Abs(e.GetX() - _startX) > _slop:
                    _dragging = true; // a slide, not a tap on a word: the track takes it from here
                    return true;
                default:
                    return false;
            }
        }

        public override bool OnTouchEvent(MotionEvent? e)
        {
            if (e is null || _answered)
                return false;
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    _startX = e.GetX();
                    _dragging = false;
                    return true;
                case MotionEventActions.Move:
                    var dx = e.GetX() - _startX;
                    if (!_dragging && Math.Abs(dx) > _slop)
                        _dragging = true;
                    if (_dragging)
                    {
                        _dx = Math.Clamp(dx, -MaxSlide, MaxSlide);
                        Invalidate();
                    }
                    return true;
                case MotionEventActions.Up:
                    var end = _dx;
                    _dragging = false;
                    if (end >= _threshold)
                        Answer(will: true);
                    else if (end <= -_threshold)
                        Answer(will: false);
                    Invalidate(); // a short slide springs back
                    return true;
                case MotionEventActions.Cancel:
                    _dragging = false;
                    Invalidate();
                    return true;
                default:
                    return base.OnTouchEvent(e);
            }
        }

        protected override void DispatchDraw(Canvas canvas)
        {
            if (!_dragging && !_answered)
                _dx = !_moving || Math.Abs(_dx) < 0.5f ? 0 : _dx * 0.75f; // springs back
            var sway = !_dragging && _dx == 0 && _moving
                ? (float)Math.Sin(SystemClock.UptimeMillis() % 2800 / 2800.0 * 2 * Math.PI) * Dp(Context!, 6)
                : 0;
            _knob.TranslationX = _dx + sway;

            _bounds.Set(0, 0, Width, Height);
            var r = Height / 2f;
            canvas.DrawRoundRect(_bounds, r, r, _track);
            if (_dx != _shownDx)
            {
                _shownDx = _dx;
                var yes = Math.Clamp(_dx / _threshold, 0, 1);
                var no = Math.Clamp(-_dx / _threshold, 0, 1);
                _fill.SetShader(new LinearGradient(0, 0, Width, 0,
                    new int[] { Argb(no * 0.45f, 142, 142, 147), Argb(0, 142, 142, 147), Argb(0, 139, 129, 195), Argb(0.2f + yes * 0.5f, 139, 129, 195) },
                    new float[] { 0f, 0.5f, 0.5f, 1f }, Shader.TileMode.Clamp!));
            }
            canvas.DrawRoundRect(_bounds, r, r, _fill);
            base.DispatchDraw(canvas);
            if (_moving)
                PostInvalidateOnAnimation();
        }

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            _shownDx = float.NaN; // the gradient is as wide as the track
        }

        private static int Argb(float alpha, int r, int g, int b) =>
            unchecked(((int)Math.Round(Math.Clamp(alpha, 0, 1) * 255) << 24) | (r << 16) | (g << 8) | b);
    }
}
