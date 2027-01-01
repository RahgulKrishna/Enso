using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Android.Widget;
using AndroidX.Core.View;
using SmallSteps.Core;
using SmallSteps.UI.Services;
using Application = Android.App.Application;
using Canvas = Android.Graphics.Canvas;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using Path = Android.Graphics.Path;
using RectF = Android.Graphics.RectF;
using View = Android.Views.View;

namespace SmallSteps.Mobile;

/// <summary>
/// The full-screen alarm, shaped like an incoming call: slide right for "I will", left for "Not today" (or tap two round
/// buttons), or tap a "Remind me in" time or "Later today". It is Android's own screen, not the app's web view, so it shows at once (no
/// logo, no loading), in a task of its own: answering goes back to whatever was open (another app, the lock screen) and
/// leaves no Ensō card in Recent apps. Its style (Poster, Sentence, Ensō, Full colour), answer and colour are chosen in You →
/// Alarm screen, and are the same in both looks of the app; AlarmPreview.razor draws it in small. The habit's name is the
/// biggest thing to read. A volume button silences it, as with a call; the screen stays, to be answered.
/// </summary>
[Register("com.rahgulkrishna.enso.AlarmActivity")]
public sealed class AlarmActivity : Activity
{
    private static AlarmActivity? _shown;

    private readonly Handler _clock = new(Looper.MainLooper!);
    private Java.Lang.Runnable? _tick;
    private string? _habitId;
    private Habit? _habit;
    private Action<string, string>? _showTime; // "9:30" and "PM", wherever this style shows them
    private FrameLayout? _root;
    private Palette? _palette;
    private int _streak;
    private Action<string>? _pending; // the answer given, carried out once its line has been read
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
        var id = _habitId;
        _habitId = null; // so finishing the one just answered doesn't close the screen the new one needs
        Complete(id);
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

    protected override void OnStop()
    {
        Complete(_habitId); // left while the line still showed: the answer counts all the same
        base.OnStop();
    }

    /// <summary>A volume button silences the alarm, as with a call, and doesn't change the volume.</summary>
    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        if (!IsVolume(keyCode))
            return base.OnKeyDown(keyCode, e);
        AlarmSound.Silence("a volume button");
        return true;
    }

    public override bool OnKeyUp(Keycode keyCode, KeyEvent? e) => IsVolume(keyCode) || base.OnKeyUp(keyCode, e);

    private static bool IsVolume(Keycode key) => key is Keycode.VolumeUp or Keycode.VolumeDown or Keycode.VolumeMute;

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
        if (_pending is not null || (_habitId is not null && AlarmSound.IsRinging))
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
        var habit = id == AlarmText.TestId ? AlarmText.SampleHabit : book.Find(id);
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
        _streak = book.StreakOn(id, DateOnly.FromDateTime(DateTime.Now));
        var page = Build(habit, _streak, book.Look ?? new AlarmLook());
        SetContentView(page);
        page.Post(() => AndroidPhoneAlarms.Log($"alarm screen shown for {habit.Name}{AndroidPhoneAlarms.SinceRang(id)}"));
        return true;
    }

    private void Tick()
    {
        ShowTime();
        if (_tick is not null)
            _clock.PostDelayed(_tick, 15_000);
    }

    // ---------- answers ----------

    private void Answer(bool will)
    {
        if (_habit is { } habit)
            Say(AlarmText.Answered(habit, will, _streak, DateOnly.FromDateTime(DateTime.Now)), will, id => AndroidPhoneAlarms.Instance.Answer(id, will));
    }

    private void Snooze(int minutes)
    {
        if (_habit is { } habit)
            Say(AlarmText.Snoozed(habit, minutes, DateTime.Now), will: false, id => AndroidPhoneAlarms.Instance.Snooze(id, minutes));
    }

    private void PutOff(DateTime at)
    {
        if (_habit is { } habit)
            Say(AlarmText.PutOff(habit, at), will: false, id => AndroidPhoneAlarms.Instance.SnoozeUntil(id, at));
    }

    /// <summary>
    /// The sound stops at once and the reply fills the screen: "Awesome! Read · 22 days in a row", on the alarm colour for
    /// "I will" and on black for the rest. A moment later, or at a tap, the answer is carried out and the screen closes.
    /// </summary>
    private void Say(AlarmReply reply, bool will, Action<string> answer)
    {
        if (_habitId is not { } id || _left || _pending is not null)
            return;
        _pending = answer;
        AlarmSound.Stop(id); // another habit's alarm goes on
        void Done()
        {
            if (_habitId == id)
                Complete(id);
        }
        if (_root is not null && _palette is { } p)
        {
            var said = ReplyView(reply, will, p);
            said.Click += (_, _) => Done();
            _root.AddView(said, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            _root.SetBackgroundColor(will ? p.Fill : Color.Black);
            Bars(will ? p.Fill : Color.Black, !will || p.FillIsDark);
            if (Moving(this))
            {
                said.Alpha = 0;
                said.Animate()!.Alpha(1)!.SetDuration(180)!.Start();
            }
        }
        _clock.PostDelayed(Done, 1800);
    }

    /// <summary>Carries out the answer given, once, and closes the screen if it still shows that habit.</summary>
    private void Complete(string? id)
    {
        if (_pending is not { } answer || id is null)
            return;
        _pending = null;
        if (_left)
            return; // answered in the notification meanwhile
        answer(id);
        if (_habitId == id)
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

    private View Build(Habit habit, int streak, AlarmLook look)
    {
        var style = AlarmStyles.Of(look.Style).Key;
        var p = new Palette(AlarmColours.Of(look.Colour), style == AlarmStyles.Full);
        var metrics = Resources!.DisplayMetrics!;
        var tall = metrics.HeightPixels / metrics.Density; // a short screen gets a smaller clock, so the answers always fit
        var large = style is AlarmStyles.Poster or AlarmStyles.Sentence; // the words take all the room there is
        var later = AlarmText.Later(habit, DateTime.Now);
        var side = large ? GravityFlags.Start : GravityFlags.CenterHorizontal;

        var page = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        page.SetGravity(side);
        page.SetPadding(Dp(22), Dp(style == AlarmStyles.Full ? 48 : 32), Dp(22), Dp(24));

        var name = habit.Name.Trim();
        var detail = AlarmText.Detail(habit.Note, streak);
        if (large)
        {
            LargeWords(page, style, name, p);
            if (detail.Length > 0)
                page.AddView(Text(this, detail, 15, p.Muted), Wrap(side, top: 10));
            page.AddView(new View(this), new LinearLayout.LayoutParams(1, Dp(24)));
        }
        else
        {
            if (style == AlarmStyles.Enso)
            {
                var size = Math.Clamp(tall - (later is null ? 430 : 478), 130, 252);
                var clock = new EnsoClock(this, p);
                page.AddView(clock, new LinearLayout.LayoutParams(Dp(size), Dp(size)) { BottomMargin = Dp(16) });
                _showTime = clock.Set;
            }
            else
            {
                var top = Text(this, "", 22, p.Text, 600);
                page.AddView(top, Wrap(side));
                _showTime = (time, half) => top.Text = $"{time} {half}";
            }
            page.AddView(Text(this, AlarmText.Lead(name), 15, p.Ink, 600), Wrap(side, top: style == AlarmStyles.Enso ? 0 : 22));
            page.AddView(NameView(name, style == AlarmStyles.Enso ? 52 : 76, p, side), Wrap(side, top: 5));
            if (detail.Length > 0)
                page.AddView(Text(this, detail, 15, p.Muted), Wrap(side, top: 6));
            page.AddView(new View(this), new LinearLayout.LayoutParams(1, 0, 1f)); // the space between
        }
        ShowTime();

        if (AlarmReplies.Of(look.Answer).Key == AlarmReplies.Buttons)
            page.AddView(RoundButtons(p), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        else
            page.AddView(new SlideTrack(this, p, () => Answer(will: true), () => Answer(will: false)),
                new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(76)));

        page.AddView(Text(this, "Remind me in", 13, p.Muted, 600), Wrap(GravityFlags.CenterHorizontal, top: 16));
        page.AddView(Snoozes(p), Wrap(GravityFlags.CenterHorizontal, top: 2));
        if (later is { } at)
            page.AddView(Pill(AlarmText.LaterButton(at), p, () => PutOff(at)), Wrap(GravityFlags.CenterHorizontal));

        // the page keeps clear of the status and navigation bars
        var root = new FrameLayout(this);
        root.SetFitsSystemWindows(true);
        root.SetBackgroundColor(p.Page);
        root.AddView(page, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        _root = root;
        _palette = p;
        Bars(p.Page, p.LightIcons);
        return root;
    }

    /// <summary>
    /// Poster: the time over the habit's name, both as wide as the screen. Sentence: "It’s 9:30. You need to Read.", one
    /// block of words. A long name gets smaller and takes more lines; it stands on the answers, with the free room above.
    /// </summary>
    private void LargeWords(LinearLayout page, string style, string name, Palette p)
    {
        if (style == AlarmStyles.Sentence)
        {
            var sentence = new WordsView(this, p, 100);
            page.AddView(sentence, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
            _showTime = (time, half) => sentence.Set(BigWords.Sentence(name, time), $"It's {time} {half}. {AlarmText.Title(name)}");
            return;
        }

        var top = Text(this, "", 17, p.Ink, 700);
        page.AddView(top, Wrap(GravityFlags.Start));
        var clock = new WordsView(this, p, 170);
        page.AddView(clock, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(14) });
        _showTime = (time, half) =>
        {
            top.Text = $"{DateTime.Now.DayOfWeek} · {half}";
            clock.Set(BigWords.Of(time, BigTone.Time), $"{time} {half}");
        };

        var room = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        room.SetGravity(GravityFlags.Bottom | GravityFlags.Start);
        room.AddView(Text(this, AlarmText.Lead(name), 17, p.Ink, 600), Wrap(GravityFlags.Start));
        var task = new WordsView(this, p, 170);
        task.Set(BigWords.Of(name, BigTone.Task), name);
        room.AddView(task, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(12) });
        page.AddView(room, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f) { TopMargin = Dp(20) });
    }

    /// <summary>The reply over the whole screen: a tick for "I will", the words, and what the answer did.</summary>
    private LinearLayout ReplyView(AlarmReply reply, bool will, Palette p)
    {
        Color page = will ? p.Fill : Color.Black, ink = will ? p.OnFill : Color.ParseColor("#F5F5F7");
        var view = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical, Clickable = true }; // covers the buttons under it
        view.SetGravity(GravityFlags.Center);
        view.SetPadding(Dp(28), 0, Dp(28), 0);
        view.SetBackgroundColor(page);
        view.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite; // read out when it appears
        if (will)
            view.AddView(new MarkView(this, CheckPath, ink, page), new LinearLayout.LayoutParams(Dp(92), Dp(92)) { BottomMargin = Dp(28) });
        var words = Text(this, reply.Words, 0, ink, 800);
        words.SetTextSize(ComplexUnitType.Dip, 44);
        words.LetterSpacing = -0.04f;
        view.AddView(words, Wrap(GravityFlags.CenterHorizontal));
        view.AddView(Text(this, reply.Line, 17, will ? ink : p.Quiet, 500), Wrap(GravityFlags.CenterHorizontal, top: 12));
        return view;
    }

    /// <summary>The time now, wherever this style shows it.</summary>
    private void ShowTime()
    {
        var time = AlarmText.Clock(TimeOnly.FromDateTime(DateTime.Now)); // "9:30 PM"
        var space = time.LastIndexOf(' ');
        _showTime?.Invoke(time[..space], time[(space + 1)..]);
    }

    /// <summary>The habit's name, the biggest words on the screen. A long one gets smaller, so that no word is cut.</summary>
    private TextView NameView(string name, float size, Palette p, GravityFlags side)
    {
        var view = Text(this, name, 0, p.Text, 800);
        view.LetterSpacing = -0.04f;
        view.Gravity = side;
        view.SetMaxLines(3);
        view.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        view.SetIncludeFontPadding(false);
        size *= name.Length switch { > 28 => .5f, > 12 => .62f, > 8 => .78f, _ => 1f };
        var room = Resources!.DisplayMetrics!.WidthPixels - Dp(48);
        var longest = name.Split(' ').MaxBy(w => w.Length) ?? name;
        view.SetTextSize(ComplexUnitType.Dip, size);
        while (size > 20 && view.Paint!.MeasureText(longest) > room)
            view.SetTextSize(ComplexUnitType.Dip, size -= 2);
        return view;
    }

    /// <summary>"Not today" and "I will" as two round buttons, like an incoming call.</summary>
    private LinearLayout RoundButtons(Palette p)
    {
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetPadding(Dp(16), 0, Dp(16), 0);
        foreach (var will in new[] { false, true })
        {
            var button = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical, Clickable = true, Focusable = true };
            button.SetGravity(GravityFlags.CenterHorizontal);
            button.AddView(new MarkView(this, will ? CheckPath : CrossPath, will ? p.Main : null, will ? p.OnMain : p.Text),
                new LinearLayout.LayoutParams(Dp(78), Dp(78)));
            button.AddView(Text(this, will ? AlarmText.Will : AlarmText.NotToday, 14, p.Text, 600), Wrap(GravityFlags.CenterHorizontal, top: 9));
            button.Click += (_, _) => Answer(will);
            if (will)
                row.AddView(new View(this), new LinearLayout.LayoutParams(0, 1, 1f));
            row.AddView(button, new LinearLayout.LayoutParams(Dp(104), ViewGroup.LayoutParams.WrapContent));
        }
        return row;
    }

    /// <summary>5, 10 and 15 min: small pills, each with a full 48 dp to touch.</summary>
    private LinearLayout Snoozes(Palette p)
    {
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        foreach (var minutes in AlarmText.SnoozeMinutes)
            row.AddView(Pill($"{minutes} min", p, () => Snooze(minutes)));
        return row;
    }

    private TextView Pill(string text, Palette p, Action tapped)
    {
        var chip = Text(this, text, 14, p.Text, 600);
        var pill = new GradientDrawable();
        pill.SetCornerRadius(Dp(17));
        pill.SetColor(p.Chip);
        if (p.ChipRim is { } rim)
            pill.SetStroke(Dp(1), rim);
        chip.Background = new InsetDrawable(pill, Dp(5), Dp(7), Dp(5), Dp(7));
        chip.SetPadding(Dp(20), 0, Dp(20), 0);
        chip.SetMinHeight(Dp(48));
        chip.Clickable = true;
        chip.Click += (_, _) => tapped();
        return chip;
    }

    /// <summary>The status and navigation bars take the page's colour, with icons that stay readable on it.</summary>
    private void Bars(Color page, bool lightIcons)
    {
        if (Window is not { } window)
            return;
#pragma warning disable CA1422, CS0618 // the bar colours: still how it's done before Android 15
        window.SetStatusBarColor(page);
        window.SetNavigationBarColor(page);
#pragma warning restore CA1422, CS0618
        var icons = WindowCompat.GetInsetsController(window, window.DecorView);
        icons.AppearanceLightStatusBars = !lightIcons;
        icons.AppearanceLightNavigationBars = !lightIcons;
    }

    // ---------- drawing ----------

    // in the 24 × 24 box the app's icons use
    private const string LeftPath = "M15 5L8 12L15 19";
    private const string RightPath = "M9 5L16 12L9 19";
    private const string CheckPath = "M20 6L9 17L4 12";
    private const string CrossPath = "M18 6L6 18M6 6L18 18";

    /// <summary>The screen's colours: black with the alarm colour, or all of it in that colour ("Full colour").</summary>
    private sealed class Palette(AlarmColour colour, bool full)
    {
        public bool Full { get; } = full;
        public Color Page { get; } = full ? Color.ParseColor(colour.Page) : Color.Black;
        public Color Text { get; } = Color.ParseColor(full ? colour.OnPage : "#F5F5F7");
        public Color Muted { get; } = Color.ParseColor(full ? colour.OnPage : "#A1A1A6");
        public Color Ink { get; } = Color.ParseColor(full ? colour.OnPage : colour.Ink);
        public Color Main { get; } = Color.ParseColor(full ? colour.OnPage : colour.Base);
        public Color OnMain { get; } = Color.ParseColor(full ? colour.Page : colour.OnBase);
        public Color Chip { get; } = full ? Color.Transparent : Color.ParseColor("#1C1C1E");
        public Color? ChipRim { get; } = full ? Color.ParseColor(colour.OnPage) : null;
        public Color Fill { get; } = Color.ParseColor(colour.Page);
        public Color OnFill { get; } = Color.ParseColor(colour.OnPage);
        public Color Filler { get; } = Color.ParseColor("#7C7C82"); // "It's", "You need to"
        public Color Quiet { get; } = Color.ParseColor("#A1A1A6");
        public bool FillIsDark { get; } = colour.OnPage == "#FFFFFF";
        public bool LightIcons { get; } = !full || colour.OnPage == "#FFFFFF";
    }

    private static LinearLayout.LayoutParams Wrap(GravityFlags side) =>
        new(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { Gravity = side };

    private LinearLayout.LayoutParams Wrap(GravityFlags side, int top)
    {
        var wrap = Wrap(side);
        wrap.TopMargin = Dp(top);
        return wrap;
    }

    private static TextView Text(Context context, string text, float sp, Color color, int weight = 400)
    {
        var view = new TextView(context) { Text = text, Gravity = GravityFlags.Center, Typeface = Weight(weight) };
        if (sp > 0)
            view.SetTextSize(ComplexUnitType.Sp, sp);
        view.SetTextColor(color);
        return view;
    }

    /// <summary>A font weight (600 semi-bold, 800 extra bold); plain or bold before Android 9.</summary>
    private static Typeface Weight(int weight) =>
        OperatingSystem.IsAndroidVersionAtLeast(28) ? Typeface.Create(Typeface.Default, weight, false)!
        : weight >= 600 ? Typeface.DefaultBold! : Typeface.Default!;

    /// <summary>A colour with this much of its own alpha (0–1), as an ARGB int.</summary>
    private static int Fade(float alpha, Color c) =>
        unchecked(((int)Math.Round(Math.Clamp(alpha, 0, 1) * 255) << 24) | (c.R << 16) | (c.G << 8) | c.B);

    private static Path ParsePath(string data) => AndroidX.Core.Graphics.PathParser.CreatePathFromPathData(data) ?? new Path();

    /// <summary>Draws a 24 × 24 line icon this large round a middle point.</summary>
    private static void DrawIcon(Canvas canvas, Path icon, float cx, float cy, float size, float stroke, Paint paint)
    {
        canvas.Save();
        canvas.Translate(cx - size / 2, cy - size / 2);
        canvas.Scale(size / 24f, size / 24f);
        paint.StrokeWidth = stroke;
        canvas.DrawPath(icon, paint);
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

    /// <summary>The time, drawn as large as the style asks.</summary>
    private abstract class ClockView(Context context) : View(context)
    {
        /// <summary>"9:30".</summary>
        protected string Time { get; private set; } = "";

        /// <summary>"PM".</summary>
        protected string Half { get; private set; } = "";

        public void Set(string time, string half)
        {
            Time = time;
            Half = half;
            ContentDescription = $"{time} {half}";
            Invalidate();
        }
    }

    /// <summary>Words as large as the room allows, standing on its bottom edge: a time, a habit's name or a sentence.</summary>
    private sealed class WordsView : View
    {
        private const float Smallest = 28;
        private readonly Palette _p;
        private readonly float _largest;
        private readonly Paint _paint;
        private IReadOnlyList<IReadOnlyList<BigWord>> _rows = [];
        private (int Width, int Height, BigLines Lines)? _fitted;
        private float _above, _below, _pitch; // of the font size

        public WordsView(Context context, Palette p, float largest) : base(context)
        {
            _p = p;
            _largest = Dp(context, largest);
            _paint = new Paint(PaintFlags.AntiAlias);
            _paint.SetTypeface(Weight(800));
            _paint.LetterSpacing = -0.04f;
        }

        public void Set(IReadOnlyList<IReadOnlyList<BigWord>> rows, string spoken)
        {
            if (spoken == ContentDescription)
                return; // the same minute still
            _rows = rows;
            ContentDescription = spoken;
            // the tallest and deepest letters used, so that every script keeps clear of the lines round it
            var all = string.Join(' ', rows.SelectMany(r => r).Select(w => w.Text));
            var box = new Android.Graphics.Rect();
            _paint.TextSize = 100;
            _paint.GetTextBounds(all, 0, all.Length, box);
            _above = -box.Top / 100f;
            _below = Math.Max(0, box.Bottom) / 100f;
            _pitch = Math.Max(0.98f, _above + _below + 0.03f);
            _fitted = null;
            RequestLayout();
            Invalidate();
        }

        private BigLines Fitted(int width, int height)
        {
            if (_fitted is { } f && f.Width == width && f.Height == height)
                return f.Lines;
            _paint.TextSize = 100;
            var lines = BigWords.Fit(_rows, width, height, _largest, Dp(Context!, Smallest), s => _paint.MeasureText(s) / 100, _above + _below, _pitch);
            _fitted = (width, height, lines);
            return lines;
        }

        private int Tall(BigLines f) => (int)Math.Ceiling(f.Size * (_above + _below + _pitch * Math.Max(0, f.Lines.Count - 1)));

        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            var width = MeasureSpec.GetSize(widthMeasureSpec);
            var height = MeasureSpec.GetSize(heightMeasureSpec);
            var mode = MeasureSpec.GetMode(heightMeasureSpec);
            if (mode == MeasureSpecMode.Unspecified)
                height = Resources!.DisplayMetrics!.HeightPixels;
            if (mode != MeasureSpecMode.Exactly && width > 0)
                height = Math.Min(height, Tall(Fitted(width, height)));
            SetMeasuredDimension(width, height);
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            if (Width <= 0 || Height <= 0 || _rows.Count == 0)
                return;
            // measured with more room than it took: the same lines, not a new fit into the smaller box
            var f = _fitted is { } known && known.Width == Width && Tall(known.Lines) <= Height ? known.Lines : Fitted(Width, Height);
            var size = (float)f.Size;
            _paint.TextSize = size;
            var space = _paint.MeasureText("a b") - _paint.MeasureText("ab");
            var y = Height - _below * size - (f.Lines.Count - 1) * _pitch * size;
            var box = new Android.Graphics.Rect();
            foreach (var line in f.Lines)
            {
                _paint.GetTextBounds(line[0].Text, 0, line[0].Text.Length, box);
                float x = -box.Left; // past the letter's own side space, so it lines up with the small words
                foreach (var word in line)
                {
                    _paint.Color = word.Tone switch { BigTone.Time => _p.Main, BigTone.Task => _p.Text, _ => _p.Filler };
                    canvas.DrawText(word.Text, x, y, _paint);
                    x += _paint.MeasureText(word.Text) + space;
                }
                y += _pitch * size;
            }
        }
    }

    /// <summary>Ensō: the brush circle, breathing slowly, with the time inside.</summary>
    private sealed class EnsoClock : ClockView
    {
        private static readonly Path Circle = ParsePath(SmallSteps.UI.Components.EnsoBrush.Ink);
        private readonly Paint _ink;
        private readonly Paint _time;
        private readonly Paint _half;
        private readonly bool _moving;

        public EnsoClock(Context context, Palette p) : base(context)
        {
            _ink = new Paint(PaintFlags.AntiAlias) { Color = p.Main };
            _time = new Paint(PaintFlags.AntiAlias) { Color = p.Text, TextAlign = Paint.Align.Center };
            _time.SetTypeface(Weight(700));
            _time.LetterSpacing = -0.05f;
            _half = new Paint(PaintFlags.AntiAlias) { Color = p.Ink, TextAlign = Paint.Align.Center };
            _half.SetTypeface(Weight(700));
            _moving = Moving(context);
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            float size = Math.Min(Width, Height), c = size / 2f;
            var breath = _moving ? (float)(1 - Math.Cos(SystemClock.UptimeMillis() % 3400 / 3400.0 * 2 * Math.PI)) / 2 : 1f;
            canvas.Save();
            var scale = size / 400f * (0.96f + 0.04f * breath);
            canvas.Translate(c, c);
            canvas.Scale(scale, scale);
            canvas.Translate(-256, -256); // the drawing's middle
            canvas.DrawPath(Circle, _ink);
            canvas.Restore();
            _time.TextSize = size * 0.21f;
            _half.TextSize = size * 0.066f;
            canvas.DrawText(Time, c, c + size * 0.045f, _time);
            canvas.DrawText(Half, c, c + size * 0.145f, _half);
            if (_moving)
                PostInvalidateOnAnimation();
        }
    }

    /// <summary>A round button's face: a mark on a filled circle, or in an outline.</summary>
    private sealed class MarkView : View
    {
        private readonly Path _mark;
        private readonly Paint _circle;
        private readonly Paint _line;
        private readonly bool _filled;

        public MarkView(Context context, string mark, Color? fill, Color line) : base(context)
        {
            _mark = ParsePath(mark);
            _filled = fill is not null;
            _circle = fill is { } f ? new Paint(PaintFlags.AntiAlias) { Color = f } : Line(line);
            if (!_filled)
                _circle.StrokeWidth = Dp(context, 2);
            _line = Line(line);
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            float c = Width / 2f;
            canvas.DrawCircle(c, c, _filled ? c : c - _circle.StrokeWidth / 2, _circle);
            DrawIcon(canvas, _mark, c, c, Width * 0.41f, 2.2f, _line);
        }
    }

    /// <summary>The slider's knob: two arrows at rest; a tick or a cross once letting go would answer.</summary>
    private sealed class KnobView : View
    {
        private static readonly Path ArrowLeft = ParsePath(LeftPath), ArrowRight = ParsePath(RightPath), Check = ParsePath(CheckPath), Cross = ParsePath(CrossPath);
        private readonly Palette _p;
        private readonly Paint _disc = new(PaintFlags.AntiAlias);
        private readonly Paint? _rim;
        private readonly Paint _line;
        private int _side;

        public KnobView(Context context, Palette p) : base(context)
        {
            _p = p;
            _disc.Color = p.Full ? p.Main : Color.Argb(61, 255, 255, 255);
            _line = Line(Color.White);
            if (!p.Full)
            {
                _rim = Line(Color.White);
                _rim.StrokeWidth = Dp(context, 1.2f);
            }
            ContentDescription = $"Slide right for {AlarmText.Will}, left for {AlarmText.NotToday}";
        }

        /// <summary>1: I will. -1: Not today. 0: neither yet.</summary>
        public void SetSide(int side)
        {
            if (side == _side)
                return;
            _side = side;
            if (side != 0)
                PerformHapticFeedback(FeedbackConstants.ClockTick);
            Invalidate();
        }

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            _rim?.SetShader(Rim(w, h));
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            float c = Width / 2f;
            canvas.DrawCircle(c, c, c, _disc);
            if (_rim is not null)
                canvas.DrawCircle(c, c, c - _rim.StrokeWidth / 2, _rim);
            _line.Color = _p.Full || _side > 0 ? _p.OnMain : Color.White;
            if (_side != 0)
            {
                DrawIcon(canvas, _side > 0 ? Check : Cross, c, c, Dp(Context!, 30), 2.2f, _line);
                return;
            }
            var apart = Dp(Context!, 11);
            DrawIcon(canvas, ArrowLeft, c - apart, c, Dp(Context!, 19), 3f, _line);
            DrawIcon(canvas, ArrowRight, c + apart, c, Dp(Context!, 19), 3f, _line);
        }
    }

    /// <summary>Glass's edge: bright at the top left and bottom right corners, faint between.</summary>
    private static LinearGradient Rim(float w, float h) => new(0, 0, w, h,
        new[] { Fade(.62f, Color.White), Fade(.14f, Color.White), Fade(.4f, Color.White) }, new[] { 0f, .5f, 1f }, Shader.TileMode.Clamp!);

    /// <summary>
    /// The glass slider: drag the knob right for "I will" or left for "Not today" (or tap either word). A short slide
    /// springs back. Resting, the knob sways a little; sliding fills that side, and the word there makes way for the knob.
    /// </summary>
    private sealed class SlideTrack : FrameLayout
    {
        private readonly KnobView _knob;
        private readonly TextView _no;
        private readonly TextView _yes;
        private readonly Action _onWill;
        private readonly Action _onNotToday;
        private readonly float _threshold;
        private readonly float _slop;
        private readonly bool _moving;
        private readonly Palette _p;
        private readonly Paint _track = new(PaintFlags.AntiAlias);
        private readonly Paint _rim = Line(Color.White);
        private readonly Paint _fill = new(PaintFlags.AntiAlias);
        private readonly RectF _bounds = new();
        private float _startX;
        private float _dx;
        private float _shownDx = float.NaN;
        private bool _dragging;
        private bool _answered;

        public SlideTrack(Context context, Palette p, Action onWill, Action onNotToday) : base(context)
        {
            _p = p;
            _rim.StrokeWidth = Dp(context, 1.2f);
            _onWill = onWill;
            _onNotToday = onNotToday;
            _threshold = Dp(context, 80);
            _slop = ViewConfiguration.Get(context)?.ScaledTouchSlop ?? Dp(context, 8);
            _moving = Moving(context);
            SetWillNotDraw(false);
            _no = Word(AlarmText.NotToday, will: false);
            _yes = Word(AlarmText.Will, will: true);
            _knob = new KnobView(context, p);
            AddView(_knob, new FrameLayout.LayoutParams(Dp(context, 62), Dp(context, 62), GravityFlags.Center));
        }

        /// <summary>A word in the middle of its half, beside the knob.</summary>
        private TextView Word(string text, bool will)
        {
            var word = Text(Context!, text, 15.5f, _p.Text, 600);
            word.Clickable = true;
            word.Click += (_, _) => Answer(will);
            AddView(word, new FrameLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, will ? GravityFlags.End : GravityFlags.Start));
            return word;
        }

        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            var half = Math.Max(0, MeasureSpec.GetSize(widthMeasureSpec) / 2 - Dp(Context!, 34));
            _no.LayoutParameters!.Width = half;
            _yes.LayoutParameters!.Width = half;
            base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
        }

        private float MaxSlide => Math.Max(0, Math.Min(Dp(Context!, 140), Width / 2f - Dp(Context!, 38)));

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
                ? (float)Math.Sin(SystemClock.UptimeMillis() % 2800 / 2800.0 * 2 * Math.PI) * Dp(Context!, 5)
                : 0;
            _knob.TranslationX = _dx + sway;

            var r = Height / 2f;
            if (_dx != _shownDx)
            {
                _shownDx = _dx;
                var yes = Math.Clamp(_dx / _threshold, 0, 1);
                var no = Math.Clamp(-_dx / _threshold, 0, 1);
                _knob.SetSide(_dragging && yes >= 1 ? 1 : _dragging && no >= 1 ? -1 : 0);
                _no.Alpha = Math.Clamp(1 - yes * 0.85f - no * 1.6f, 0, 1);
                _yes.Alpha = Math.Clamp(1 - no * 0.85f - yes * 1.6f, 0, 1);
                var gray = Color.ParseColor("#77777C");
                float rest = _p.Full ? 0.16f : 0.3f, more = _p.Full ? 0.3f : 0.6f;
                _fill.SetShader(new LinearGradient(0, 0, Width, 0,
                    new int[] { Fade(no * 0.85f, gray), Fade(0, gray), Fade(0, _p.Main), Fade(rest + yes * more, _p.Main) },
                    new float[] { 0f, 0.5f, 0.5f, 1f }, Shader.TileMode.Clamp!));
            }
            _bounds.Set(0, 0, Width, Height);
            canvas.DrawRoundRect(_bounds, r, r, _track);
            canvas.DrawRoundRect(_bounds, r, r, _fill);
            var edge = _rim.StrokeWidth / 2;
            _bounds.Inset(edge, edge);
            canvas.DrawRoundRect(_bounds, r - edge, r - edge, _rim);
            base.DispatchDraw(canvas);
            if (_moving)
                PostInvalidateOnAnimation();
        }

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            _shownDx = float.NaN; // the gradients are as large as the track
            // the colours as an array: two single ints would go to Android's newer "long" colours, which crashes
            var (top, bottom) = _p.Full ? (Fade(.16f, Color.Black), Fade(.16f, Color.Black)) : (Fade(.13f, Color.White), Fade(.05f, Color.White));
            _track.SetShader(new LinearGradient(0, 0, 0, h, new int[] { top, bottom }, new float[] { 0f, 1f }, Shader.TileMode.Clamp!));
            _rim.SetShader(Rim(w, h));
        }
    }
}
