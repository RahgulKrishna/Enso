using Android.Content;
using Android.Media;
using Android.OS;
using AudioMode = Android.Media.Mode;
using AudioStream = Android.Media.Stream;

namespace SmallSteps.Mobile;

/// <summary>
/// The alarm's ring and vibration, played by Ensō itself on the alarm volume, like the Clock app. A notification's
/// sound is the phone's to decide: it stays quiet on vibrate, while a video plays, or when the phone maker changes
/// it. An alarm must ring anyway. Other sound (a video, music) pauses while it rings. It stops when answered, when
/// a volume button is pressed, or after two minutes.
/// </summary>
internal static class AlarmSound
{
    public static readonly TimeSpan RingFor = TimeSpan.FromMinutes(2);

    private static readonly object Lock = new();
    private static readonly HashSet<string> Ringing = [];
    private static readonly Handler Main = new(Looper.MainLooper!);
    private static readonly Java.Lang.Runnable RingOut = new(OnTimeout);
    private static MediaPlayer? _player;
    private static Vibrator? _vibrator;
    private static AudioFocusRequestClass? _focus;
    private static VolumeButtons? _volume;

    private static Context Ctx => Android.App.Application.Context;

    public static bool IsRinging
    {
        get
        {
            lock (Lock)
                return Ringing.Count > 0;
        }
    }

    public static bool IsRingingFor(string habitId)
    {
        lock (Lock)
            return Ringing.Contains(habitId);
    }

    /// <summary>The habit whose alarm rings now (the latest, if two ring at once), or null.</summary>
    public static string? Current { get; private set; }

    public static AudioAttributes Attributes { get; } =
        new AudioAttributes.Builder()!.SetUsage(AudioUsageKind.Alarm)!.SetContentType(AudioContentType.Sonification)!.Build()!;

    /// <summary>Starts ringing for this habit (or keeps ringing, for another two minutes).</summary>
    public static void Start(string habitId)
    {
        lock (Lock)
        {
            Ringing.Add(habitId);
            Current = habitId;
            if (_player is null && _vibrator is null)
            {
                Vibrate();
                Play();
                ListenForVolume();
            }
        }
        Main.RemoveCallbacks(RingOut);
        Main.PostDelayed(RingOut, (long)RingFor.TotalMilliseconds);
    }

    /// <summary>Stops this habit's ring; the sound stops when no alarm is left ringing.</summary>
    public static void Stop(string habitId)
    {
        lock (Lock)
        {
            if (!Ringing.Remove(habitId))
                return;
            if (Ringing.Count > 0)
            {
                Current = Ringing.First();
                return;
            }
        }
        StopAll();
    }

    /// <summary>
    /// Sound and vibration off, as a volume button does with a call. The alarm itself goes on: its screen and
    /// notification wait for an answer until it times out. False when it was quiet already.
    /// </summary>
    public static bool Silence(string by)
    {
        lock (Lock)
        {
            if (_player is null && _vibrator is null)
                return false;
            Quiet(); // what paused for the alarm (a video) stays paused until it's answered
        }
        AndroidPhoneAlarms.Log($"silenced by {by}");
        return true;
    }

    /// <summary>
    /// The volume buttons while another app is in front (only the alarm's banner shows): they change the volume, and
    /// Android says so. On the alarm screen itself the button comes straight to it (AlarmActivity.OnKeyDown).
    /// </summary>
    private static void ListenForVolume()
    {
        if (_volume is not null)
            return;
        try
        {
            var volume = new VolumeButtons();
            AndroidX.Core.Content.ContextCompat.RegisterReceiver(Ctx, volume,
                new IntentFilter("android.media.VOLUME_CHANGED_ACTION"), AndroidX.Core.Content.ContextCompat.ReceiverNotExported);
            _volume = volume;
        }
        catch (Exception e)
        {
            AndroidPhoneAlarms.Log("can't hear the volume buttons: " + e.GetType().Name);
        }
    }

    private sealed class VolumeButtons : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            if (intent is null)
                return;
            var now = intent.GetIntExtra("android.media.EXTRA_VOLUME_STREAM_VALUE", -1);
            if (now != intent.GetIntExtra("android.media.EXTRA_PREV_VOLUME_STREAM_VALUE", now))
                Silence("the volume changing");
        }
    }

    /// <summary>Ends the sound and the vibration. Call it with the lock held.</summary>
    private static void Quiet()
    {
        try
        {
            _player?.Stop();
        }
        catch (Exception)
        {
            // already stopped
        }
        _player?.Release();
        _player = null;
        _vibrator?.Cancel();
        _vibrator = null;
        if (_volume is not null)
        {
            try
            {
                Ctx.UnregisterReceiver(_volume);
            }
            catch (Exception)
            {
                // wasn't registered any more
            }
            _volume = null;
        }
    }

    private static void OnTimeout()
    {
        string[] unanswered;
        lock (Lock)
            unanswered = Ringing.ToArray();
        AndroidPhoneAlarms.Log($"no answer in {RingFor.TotalMinutes:0} min: stopped ringing ({string.Join(", ", unanswered)})");
        StopAll();
        foreach (var id in unanswered)
        {
            AndroidPhoneAlarms.CancelNotification(id);
            AlarmActivity.Close(id);
        }
    }

    private static void StopAll()
    {
        lock (Lock)
        {
            Ringing.Clear();
            Current = null;
            Quiet();
            if (_focus is not null && OperatingSystem.IsAndroidVersionAtLeast(26))
                Audio?.AbandonAudioFocusRequest(_focus);
            _focus = null;
        }
        Main.RemoveCallbacks(RingOut);
        AlarmService.Finish();
    }

    private static AudioManager? Audio => (AudioManager?)Ctx.GetSystemService(Context.AudioService);

    /// <summary>The phone's alarm sound, on loop, on the alarm volume. Not during a call: the vibration says it.</summary>
    private static void Play()
    {
        var audio = Audio;
        if (audio is { Mode: AudioMode.InCall or AudioMode.InCommunication })
        {
            AndroidPhoneAlarms.Log("sound: on a call, so it only vibrates");
            return;
        }
        // the alarm sound the user picked; then the phone's ringtone or notification sound if there's none
        var sounds = new[]
        {
            RingtoneManager.GetDefaultUri(RingtoneType.Alarm),
            RingtoneManager.GetActualDefaultRingtoneUri(Ctx, RingtoneType.Alarm),
            RingtoneManager.GetDefaultUri(RingtoneType.Ringtone),
            RingtoneManager.GetDefaultUri(RingtoneType.Notification),
        };
        foreach (var sound in sounds)
        {
            if (sound is null)
                continue;
            var player = new MediaPlayer();
            try
            {
                player.SetAudioAttributes(Attributes);
                player.SetDataSource(Ctx, sound);
                player.Looping = true;
                player.SetWakeMode(Ctx, WakeLockFlags.Partial); // keeps ringing with the screen off
                player.Prepare();
                if (OperatingSystem.IsAndroidVersionAtLeast(26) && audio is not null)
                {
                    // a video or music pauses while the alarm rings, and goes on after
                    _focus = new AudioFocusRequestClass.Builder(AudioFocus.GainTransient)!.SetAudioAttributes(Attributes)!.Build();
                    audio.RequestAudioFocus(_focus!);
                }
                player.Start();
                _player = player;
                AndroidPhoneAlarms.Log($"sound on: {sound}");
                return;
            }
            catch (Exception e)
            {
                player.Release();
                AndroidPhoneAlarms.Log($"sound {sound} couldn't play: {e.GetType().Name}");
            }
        }
        AndroidPhoneAlarms.NoteProblem("The alarm couldn't play a sound: the phone has no alarm sound to play");
    }

    private static void Vibrate()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            return;
        try
        {
#pragma warning disable CA1422, CS0618 // the older way still works, and is the only one before Android 12 and 13
            var vibrator = OperatingSystem.IsAndroidVersionAtLeast(31)
                ? ((VibratorManager?)Ctx.GetSystemService(Context.VibratorManagerService))?.DefaultVibrator
                : (Vibrator?)Ctx.GetSystemService(Context.VibratorService);
            if (vibrator is null || !vibrator.HasVibrator)
                return;
            // buzz, pause, buzz, rest; again until answered. Alarm vibration comes even in silent mode.
            vibrator.Vibrate(VibrationEffect.CreateWaveform(new long[] { 0, 600, 400, 600, 1200 }, 0), Attributes);
#pragma warning restore CA1422, CS0618
            _vibrator = vibrator;
        }
        catch (Exception e)
        {
            AndroidPhoneAlarms.Log("couldn't vibrate: " + e.GetType().Name);
        }
    }

    /// <summary>What decides whether an alarm is heard, for the log: "ringer vibrate, alarm volume 5/15, media playing".</summary>
    public static string State()
    {
        try
        {
            var audio = Audio;
            if (audio is null)
                return "no sound service";
            var ringer = audio.RingerMode switch
            {
                RingerMode.Silent => "SILENT",
                RingerMode.Vibrate => "vibrate",
                _ => "normal",
            };
            var volume = audio.GetStreamVolume(AudioStream.Alarm);
            var text = $"ringer {ringer}, alarm volume {(volume == 0 ? "0 (OFF)" : volume.ToString())}/{audio.GetStreamMaxVolume(AudioStream.Alarm)}";
            if (audio.IsMusicActive)
                text += ", media playing";
            if (audio.Mode is AudioMode.InCall or AudioMode.InCommunication)
                text += ", ON A CALL";
            return text;
        }
        catch (Exception e)
        {
            return "sound state: " + e.GetType().Name;
        }
    }

    /// <summary>The alarm volume is turned all the way down: the alarm can only vibrate.</summary>
    public static bool AlarmVolumeOff
    {
        get
        {
            try
            {
                return Audio?.GetStreamVolume(AudioStream.Alarm) == 0;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
