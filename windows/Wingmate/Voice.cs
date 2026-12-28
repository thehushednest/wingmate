using System.Collections.Concurrent;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;
using Wingmate.Core;

namespace Wingmate;

/// <summary>Reads answers out loud, one after another, with a voice that is part of Windows.</summary>
sealed class Voice : IDisposable
{
    readonly BlockingCollection<(int Round, string Text)> queue = [];
    readonly ManualResetEventSlim over = new();
    readonly VoiceInformation? voice;
    readonly Action finished;
    int round;

    /// <summary>`finished` runs once for every text, also for one that was cut off.</summary>
    public Voice(string language, Action finished)
    {
        this.finished = finished;
        voice = Best(language);
        if (voice is not null) new Thread(Loop) { IsBackground = true, Name = "voice" }.Start();
    }
    /// The same language, preferably the same region. A voice for another language would be hard to understand, so then there is none.
    public static VoiceInformation? Best(string language)
    {
        try
        {
            var all = SpeechSynthesizer.AllVoices.Where(v => v.Language.Split('-')[0].Equals(language.Split('-')[0], StringComparison.OrdinalIgnoreCase)).ToList();
            return all.OrderByDescending(v => v.Language.Equals(language, StringComparison.OrdinalIgnoreCase)).ThenByDescending(v => v.DisplayName.Contains("Natural", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(v => v.Id == SpeechSynthesizer.DefaultVoice.Id).FirstOrDefault();
        }
        catch (Exception e) when (Broken(e)) { return null; }
    }
    /// Editions of Windows without media features fail in several ways here. Then answers are only shown.
    static bool Broken(Exception e) => e is System.Runtime.InteropServices.COMException or InvalidOperationException or TypeLoadException or UnauthorizedAccessException or System.IO.FileNotFoundException;
    public bool Ready => voice is not null;
    public string? Name => voice?.DisplayName;
    public void Say(string text) => queue.Add((Volatile.Read(ref round), text));
    public void Stop() { Interlocked.Increment(ref round); over.Set(); }
    public void Dispose() { Stop(); queue.CompleteAdding(); }

    /// <summary>Speaks into memory only. For `doctor`.</summary>
    public static ulong Test(VoiceInformation v)
    {
        using var s = new SpeechSynthesizer { Voice = v };
        using var sound = s.SynthesizeTextToStreamAsync("ok").AsTask().GetAwaiter().GetResult();
        return sound.Size;
    }
    void Loop()
    {
        foreach (var (mine, text) in queue.GetConsumingEnumerable())
        {
            if (mine == Volatile.Read(ref round))
                try
                {
                    using var s = new SpeechSynthesizer { Voice = voice };
                    using var sound = s.SynthesizeTextToStreamAsync(text).AsTask().GetAwaiter().GetResult();
                    using var source = MediaSource.CreateFromStream(sound, sound.ContentType);
                    using var player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Speech, Source = source };
                    player.CommandManager.IsEnabled = false; // keeps it out of the media keys
                    over.Reset();
                    player.MediaEnded += (_, _) => over.Set();
                    player.MediaFailed += (_, _) => over.Set();
                    if (mine == Volatile.Read(ref round)) { player.Play(); over.Wait(TimeSpan.FromSeconds(5 + text.Length * 0.2)); player.Pause(); }
                }
                catch (Exception e) when (Broken(e)) { }
            finished();
        }
    }
}
