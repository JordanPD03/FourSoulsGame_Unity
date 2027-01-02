using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Sonido del juego: efectos (Resources/Audio/SFX) y música (Resources/Audio/Music), cargados por nombre. Si falta un archivo,
/// simplemente no suena (así se pueden ir agregando de a poco). Variantes: "dice_roll", "dice_roll_2", "dice_roll_3"... se elige una al azar.
/// Vive entre escenas; la música cambia sola según la pantalla (menú / partida / jefe / victoria). Volúmenes guardados en PlayerPrefs.
/// </summary>
public class AudioManager : MonoBehaviour
{
    public static AudioManager Instance { get; private set; }

    public const string MenuScene = "MainMenu";
    private const string PrefMusic = "vol_music", PrefSfx = "vol_sfx";
    private const int SfxVoices = 10;

    private AudioSource _musicA, _musicB; // dos para el fundido cruzado
    private bool _aActive = true;
    private string _currentTrack;
    private readonly List<AudioSource> _sfx = new List<AudioSource>();
    private int _nextVoice;
    private readonly Dictionary<string, AudioClip[]> _cache = new Dictionary<string, AudioClip[]>();
    private readonly Dictionary<string, float> _lastPlayed = new Dictionary<string, float>();
    private float _fadeT = 1f, _fadeDur = 1f;

    public static float MusicVolume { get; private set; } = 0.6f;
    public static float SfxVolume { get; private set; } = 0.8f;

    // Lo que se aplica de verdad al audio: el oído percibe el volumen en escala logarítmica, así que la barra de opciones
    // (lineal) se pasa por una curva cuadrática y un tope general más bajo (antes, con 10% ya se escuchaba fuerte).
    private const float MaxGain = 0.7f;
    private static float Curve(float v) => MaxGain * v * v;
    private static float MusicGain => Curve(MusicVolume);
    private static float SfxGain => Curve(SfxVolume);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null) return;
        var go = new GameObject("AudioManager");
        DontDestroyOnLoad(go);
        go.AddComponent<AudioManager>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        MusicVolume = PlayerPrefs.GetFloat(PrefMusic, 0.6f);
        SfxVolume = PlayerPrefs.GetFloat(PrefSfx, 0.8f);
        _musicA = NewSource(true);
        _musicB = NewSource(true);
        for (int i = 0; i < SfxVoices; i++) _sfx.Add(NewSource(false));
        SceneManager.activeSceneChanged += (_, s) => OnScene(s);
        gameObject.AddComponent<GameAudioHooks>();
        gameObject.AddComponent<UiClickSounds>();
    }

    private void Start() { OnScene(SceneManager.GetActiveScene()); }

    private AudioSource NewSource(bool loop)
    {
        var s = gameObject.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.loop = loop;
        s.spatialBlend = 0f;
        return s;
    }

    /// <summary>Pista del menú principal (la arranca MainMenuUI cuando aparece el título, después de la intro).</summary>
    public const string MenuTrack = "tittle_theme";
    /// <summary>Música de fondo de la partida.</summary>
    public const string GameTrack = "Mudeth-Innocence-Glitched-_Basement_";
    /// <summary>Lote de la partida: suenan al azar, una tras otra, sin repetirse hasta que hayan sonado todas.</summary>
    public static readonly string[] GameTracks =
    {
        "Mudeth-Innocence-Glitched-_Basement_", "Mudeth-Outside-the-Fold-_Cellar_", "Mudeth-Machine-in-the-Walls-_Mausoleum_",
        "Mudeth-Marble-Forest-_Catacombs_", "Mudeth-Mithraeum-_Dank-Depths_", "Mudeth-Subterranean-Homesick-Malign-_Caves_",
    };
    private readonly List<string> _gameBag = new List<string>();
    private string _lastGameTrack;

    private static bool IsGameTrack(string t) => t != null && System.Array.IndexOf(GameTracks, t) >= 0;

    /// <summary>Siguiente canción del lote de la partida (bolsa barajada: no se repite ninguna hasta que suenen todas).</summary>
    private string NextGameTrack()
    {
        if (_gameBag.Count == 0)
        {
            _gameBag.AddRange(GameTracks);
            for (int i = _gameBag.Count - 1; i > 0; i--) { int j = Random.Range(0, i + 1); (_gameBag[i], _gameBag[j]) = (_gameBag[j], _gameBag[i]); }
            if (_gameBag.Count > 1 && _gameBag[0] == _lastGameTrack) { (_gameBag[0], _gameBag[1]) = (_gameBag[1], _gameBag[0]); } // al rebarajar, que no repita la última
        }
        var t = _gameBag[0];
        _gameBag.RemoveAt(0);
        return t;
    }

    /// <summary>Empieza (o pasa a) otra canción al azar del lote de la partida.</summary>
    public static void PlayGameMusic(float fade = 1.2f)
    {
        var m = Instance;
        if (m == null) return;
        m.CancelBossOutro();
        for (int tries = 0; tries < GameTracks.Length; tries++)
        {
            var track = m.NextGameTrack();
            var clip = m.Pick("Music/" + track);
            if (clip == null) continue; // falta el archivo: la siguiente
            m._lastGameTrack = track;
            m.StartTrack(track, clip, 0f, false, fade); // sin bucle: al terminar sigue otra
            return;
        }
    }
    /// <summary>Música de la pantalla de victoria (en bucle).</summary>
    public const string VictoryTrack = "Isaac_victory";

    private void OnScene(Scene s)
    {
        if (s.name == MenuScene) StopMusic(0.6f); // en el menú la música espera a que termine la intro de la calavera
        else PlayGameMusic(2.5f); // entra con fundido (la del menú ya se apagó al salir de él)
    }

    /// <summary>Apaga la música con un fundido.</summary>
    public static void StopMusic(float fade = 0.8f)
    {
        var m = Instance;
        if (m == null) return;
        m.CancelBossOutro();
        m._resumeTrack = null;
        if (m._currentTrack == null) return;
        m._currentTrack = null;
        m._aActive = !m._aActive; // la pista que sonaba pasa a ser la que se apaga; la "activa" queda sin clip
        var on = m._aActive ? m._musicA : m._musicB;
        on.Stop();
        on.clip = null;
        m._fadeDur = fade;
        m._fadeT = fade <= 0f ? 1f : 0f;
    }

    /// <summary>Duración de un efecto (0 si no existe). Toma la primera variante.</summary>
    public static float ClipLength(string name)
    {
        var m = Instance;
        if (m == null) return 0f;
        var clip = m.Pick("SFX/" + name);
        return clip != null ? clip.length : 0f;
    }

    /// <summary>Efecto que se puede cortar antes de que termine (devuelve su fuente; StopHandle lo apaga con un fundido corto).</summary>
    public static AudioSource PlayHandle(string name, float volume = 1f)
    {
        var m = Instance;
        if (m == null || SfxVolume <= 0f) return null;
        var clip = m.Pick("SFX/" + name);
        if (clip == null) return null;
        var src = m.NewSource(false);
        src.clip = clip;
        src.volume = Mathf.Clamp01(volume) * SfxGain;
        src.Play();
        Destroy(src, clip.length + 0.2f);
        return src;
    }

    public static void StopHandle(AudioSource src, float fade = 0.15f)
    {
        if (src == null || Instance == null) return;
        Instance.StartCoroutine(FadeOutAndKill(src, fade));
    }

    private static System.Collections.IEnumerator FadeOutAndKill(AudioSource src, float fade)
    {
        float v0 = src != null ? src.volume : 0f, t = 0f;
        while (src != null && t < fade) { t += Time.unscaledDeltaTime; src.volume = v0 * (1f - t / fade); yield return null; }
        if (src != null) { src.Stop(); Destroy(src); }
    }

    private void Update()
    {
        // Fundido cruzado entre las dos pistas
        if (_fadeT < 1f)
        {
            _fadeT = Mathf.Min(1f, _fadeT + Time.unscaledDeltaTime / Mathf.Max(0.01f, _fadeDur));
        }
        var on = _aActive ? _musicA : _musicB;
        var off = _aActive ? _musicB : _musicA;
        on.volume = MusicGain * _fadeT;
        off.volume = MusicGain * (1f - _fadeT);
        if (_fadeT >= 1f && off.isPlaying) off.Stop();

        // Lote de la partida: cuando una canción está por terminar, entra otra al azar
        if (_bossOutro == null && IsGameTrack(_currentTrack) && on.clip != null && _fadeT >= 1f
            && (!on.isPlaying || on.clip.length - on.time < 1.2f))
            PlayGameMusic(1.2f);
    }

    // ---------------------------------------------------------------- API

    /// <summary>Efecto de sonido por nombre (sin extensión). 'minGap' evita que el mismo suene muchas veces seguidas.</summary>
    public static void Play(string name, float volume = 1f, float pitchJitter = 0.04f, float minGap = 0.05f)
    {
        var m = Instance;
        if (m == null || string.IsNullOrEmpty(name) || SfxVolume <= 0f) return;
        if (m._lastPlayed.TryGetValue(name, out var t) && Time.unscaledTime - t < minGap) return;
        var clip = m.Pick("SFX/" + name);
        if (clip == null) return;
        m._lastPlayed[name] = Time.unscaledTime;
        var src = m._sfx[m._nextVoice];
        m._nextVoice = (m._nextVoice + 1) % m._sfx.Count;
        src.pitch = 1f + Random.Range(-pitchJitter, pitchJitter);
        src.PlayOneShot(clip, Mathf.Clamp01(volume) * SfxGain);
    }

    /// <summary>Uno de varios efectos, al azar.</summary>
    public static void PlayAny(string[] names, float volume = 1f, float pitchJitter = 0.04f, float minGap = 0.05f)
    {
        if (names == null || names.Length == 0) return;
        Play(names[Random.Range(0, names.Length)], volume, pitchJitter, minGap);
    }

    /// <summary>Efecto con un tono fijo (1 = normal, menos de 1 = más grave).</summary>
    public static void PlayPitched(string name, float pitch, float volume = 1f)
    {
        var m = Instance;
        if (m == null || string.IsNullOrEmpty(name) || SfxVolume <= 0f) return;
        var clip = m.Pick("SFX/" + name);
        if (clip == null) return;
        var src = m._sfx[m._nextVoice];
        m._nextVoice = (m._nextVoice + 1) % m._sfx.Count;
        src.pitch = pitch;
        src.PlayOneShot(clip, Mathf.Clamp01(volume) * SfxGain);
    }

    /// <summary>Cambia la música (fundido cruzado). Si la pista no existe, la actual sigue sonando.</summary>
    public static void PlayMusic(string track, float fade = 1.2f)
    {
        var m = Instance;
        if (m == null || string.IsNullOrEmpty(track) || track == m._currentTrack) return;
        var clip = m.Pick("Music/" + track);
        if (clip == null) return;
        m.CancelBossOutro();
        m.StartTrack(track, clip, 0f, true, fade);
    }

    /// <summary>Pone 'clip' en la fuente libre desde 'time' y hace el fundido cruzado con la que sonaba.</summary>
    private AudioSource StartTrack(string track, AudioClip clip, float time, bool loop, float fade)
    {
        _currentTrack = track;
        _aActive = !_aActive;
        var on = _aActive ? _musicA : _musicB;
        on.Stop();
        on.clip = clip;
        on.loop = loop;
        on.volume = 0f;
        on.time = Mathf.Clamp(time, 0f, Mathf.Max(0f, clip.length - 0.05f));
        on.Play();
        _fadeDur = fade;
        _fadeT = fade <= 0f ? 1f : 0f;
        return on;
    }

    // ---------------------------------------------------------------- Música de jefe

    /// <summary>Pistas de jefe (una al azar) y cuántos segundos dura su cierre (outro) al final de la pista.</summary>
    private static readonly string[] BossTracks = { "Mudeth-Invictus-_Boss-Fight_", "Mudeth-Tandava-_Boss_" };
    // medidos en los archivos: después de un pequeño bajón de volumen empieza la frase final que termina la canción
    private static readonly Dictionary<string, float> BossOutroSeconds = new Dictionary<string, float>
    {
        { "Mudeth-Invictus-_Boss-Fight_", 6.9f }, // +1 s: se oía cortado
        { "Mudeth-Tandava-_Boss_", 6.5f },
    };

    private string _resumeTrack;
    private float _resumeTime;
    private Coroutine _bossOutro;

    public static bool BossMusicPlaying => Instance != null && Instance._currentTrack != null && System.Array.IndexOf(BossTracks, Instance._currentTrack) >= 0;

    /// <summary>Empieza una pista de jefe al azar (fundido de entrada); la que sonaba se retoma después donde se quedó.</summary>
    public static void StartBossMusic(float fade = 1.5f)
    {
        var m = Instance;
        if (m == null || BossMusicPlaying) { if (m != null) m.CancelBossOutro(); return; }
        string track = BossTracks[Random.Range(0, BossTracks.Length)];
        var clip = m.Pick("Music/" + track);
        if (clip == null) return;
        if (m._bossOutro == null) // si venía de otro cierre de jefe, se conserva la pista a la que había que volver
        {
            var cur = m._aActive ? m._musicA : m._musicB;
            m._resumeTrack = m._currentTrack;
            m._resumeTime = cur != null && cur.clip != null ? cur.time : 0f;
        }
        m.CancelBossOutro();
        m.StartTrack(track, clip, 0f, true, fade);
    }

    /// <summary>Terminó la pelea: suena el cierre de la pista de jefe hasta el final y luego vuelve la música anterior donde se quedó.</summary>
    public static void EndBossMusic()
    {
        var m = Instance;
        if (m == null || !BossMusicPlaying || m._bossOutro != null) return;
        m._bossOutro = m.StartCoroutine(m.BossOutroRoutine());
    }

    private void CancelBossOutro()
    {
        if (_bossOutro != null) { StopCoroutine(_bossOutro); _bossOutro = null; }
    }

    private System.Collections.IEnumerator BossOutroRoutine()
    {
        string track = _currentTrack;
        var src = _aActive ? _musicA : _musicB;
        var clip = src.clip;
        if (clip != null)
        {
            float outro = BossOutroSeconds.TryGetValue(track, out var o) ? o : 7f;
            float outroStart = Mathf.Max(0f, clip.length - outro);
            if (src.time < outroStart - 0.3f)
                src = StartTrack(track, clip, outroStart, false, 0.5f); // salta al cierre con un fundido corto (misma pista)
            else
                src.loop = false; // ya estaba en el cierre: que termine
            // espera a que acabe (las pistas terminan con ~1 s de silencio: el regreso empieza un poco antes)
            while (src != null && src.isPlaying && src.clip == clip && clip.length - src.time > 0.4f) yield return null;
        }
        _bossOutro = null;
        string back = _resumeTrack;
        var backClip = string.IsNullOrEmpty(back) ? null : Pick("Music/" + back);
        if (backClip != null) StartTrack(back, backClip, _resumeTime, !IsGameTrack(back), 2f); // vuelve con fundido de entrada donde se quedó
        else PlayGameMusic(2f);
        _resumeTrack = null;
    }

    public static string CurrentTrack => Instance != null ? Instance._currentTrack : null;

    public static void SetMusicVolume(float v)
    {
        MusicVolume = Mathf.Clamp01(v);
        PlayerPrefs.SetFloat(PrefMusic, MusicVolume);
    }

    public static void SetSfxVolume(float v)
    {
        SfxVolume = Mathf.Clamp01(v);
        PlayerPrefs.SetFloat(PrefSfx, SfxVolume);
    }

    private AudioClip Pick(string path)
    {
        if (!_cache.TryGetValue(path, out var clips))
        {
            var list = new List<AudioClip>();
            var first = Resources.Load<AudioClip>("Audio/" + path);
            if (first != null) list.Add(first);
            // variantes: nombre_1, nombre_2 … nombre_9 (se elige una al azar cada vez)
            for (int i = 1; i <= 9; i++)
            {
                var c = Resources.Load<AudioClip>($"Audio/{path}_{i}");
                if (c == null) { if (i == 1) continue; break; }
                list.Add(c);
            }
            clips = list.ToArray();
            _cache[path] = clips;
        }
        return clips.Length == 0 ? null : clips[Random.Range(0, clips.Length)];
    }
}
