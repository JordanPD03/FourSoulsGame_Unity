using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Teclas configurables por el jugador (Opciones → Controles). Se guardan en PlayerPrefs. Asignar una tecla que ya usa otra
/// acción se la quita a esa (queda "Sin asignar"). ESC no es configurable (cierra ventanas / abre el menú de pausa).
/// </summary>
public static class KeyBindings
{
    public enum Action { EndTurn, Chat, BonusSouls, ChainToggle, Pause, Fullscreen }

    public struct Info { public Action action; public string label; public KeyCode def; }

    public static readonly Info[] All =
    {
        new Info { action = Action.EndTurn,     label = "Terminar turno",                 def = KeyCode.Space },
        new Info { action = Action.Chat,        label = "Abrir el chat",                  def = KeyCode.Return },
        new Info { action = Action.BonusSouls,  label = "Ver almas globales (mantener)",  def = KeyCode.Tab },
        new Info { action = Action.ChainToggle, label = "Minimizar / mostrar la cadena o la ventana de efecto",  def = KeyCode.E },
        new Info { action = Action.Pause,       label = "Pausar la partida (host)",       def = KeyCode.P },
        new Info { action = Action.Fullscreen,  label = "Pantalla completa",              def = KeyCode.F11 },
    };

    private static readonly Dictionary<Action, KeyCode> s_keys = new Dictionary<Action, KeyCode>();
    private static bool s_loaded;
    private static int s_blockUntilFrame = -1;

    /// <summary>Mientras se espera la tecla a asignar, ningún atajo responde.</summary>
    public static bool Capturing { get; set; }

    private static string Pref(Action a) => "key_" + a;

    private static void Load()
    {
        if (s_loaded) return;
        s_loaded = true;
        foreach (var i in All) s_keys[i.action] = (KeyCode)PlayerPrefs.GetInt(Pref(i.action), (int)i.def);
    }

    public static KeyCode Get(Action a)
    {
        Load();
        return s_keys.TryGetValue(a, out var k) ? k : KeyCode.None;
    }

    /// <summary>Asigna la tecla; si otra acción la usaba, esa queda sin tecla.</summary>
    public static void Set(Action a, KeyCode key)
    {
        Load();
        if (key != KeyCode.None)
            foreach (var i in All)
                if (i.action != a && Get(i.action) == key) { s_keys[i.action] = KeyCode.None; PlayerPrefs.SetInt(Pref(i.action), (int)KeyCode.None); }
        s_keys[a] = key;
        PlayerPrefs.SetInt(Pref(a), (int)key);
        PlayerPrefs.Save();
        s_blockUntilFrame = Time.frameCount + 1; // la tecla recién asignada no dispara su acción en este mismo momento
    }

    public static void ResetDefaults()
    {
        Load();
        foreach (var i in All) { s_keys[i.action] = i.def; PlayerPrefs.SetInt(Pref(i.action), (int)i.def); }
        PlayerPrefs.Save();
    }

    private static bool Blocked => Capturing || Time.frameCount <= s_blockUntilFrame;

    public static bool Down(Action a)
    {
        if (Blocked) return false;
        var k = Get(a);
        if (k == KeyCode.None) return false;
        if (Input.GetKeyDown(k)) return true;
        return k == KeyCode.Return && Input.GetKeyDown(KeyCode.KeypadEnter); // Enter del teclado numérico también vale
    }

    public static bool Held(Action a)
    {
        if (Blocked) return false;
        var k = Get(a);
        return k != KeyCode.None && Input.GetKey(k);
    }

    /// <summary>Nombre legible de la tecla.</summary>
    public static string KeyName(KeyCode k)
    {
        switch (k)
        {
            case KeyCode.None: return "Sin asignar";
            case KeyCode.Space: return "Espacio";
            case KeyCode.Return: return "Enter";
            case KeyCode.KeypadEnter: return "Enter (num)";
            case KeyCode.Backspace: return "Retroceso";
            case KeyCode.Delete: return "Supr";
            case KeyCode.Insert: return "Insert";
            case KeyCode.LeftShift: return "Shift izq.";
            case KeyCode.RightShift: return "Shift der.";
            case KeyCode.LeftControl: return "Ctrl izq.";
            case KeyCode.RightControl: return "Ctrl der.";
            case KeyCode.LeftAlt: return "Alt izq.";
            case KeyCode.RightAlt: return "Alt der.";
            case KeyCode.UpArrow: return "Flecha arriba";
            case KeyCode.DownArrow: return "Flecha abajo";
            case KeyCode.LeftArrow: return "Flecha izq.";
            case KeyCode.RightArrow: return "Flecha der.";
            case KeyCode.PageUp: return "Re Pág";
            case KeyCode.PageDown: return "Av Pág";
            case KeyCode.Home: return "Inicio";
            case KeyCode.End: return "Fin";
            case KeyCode.CapsLock: return "Bloq Mayús";
        }
        if (k >= KeyCode.Alpha0 && k <= KeyCode.Alpha9) return ((int)(k - KeyCode.Alpha0)).ToString();
        if (k >= KeyCode.Keypad0 && k <= KeyCode.Keypad9) return "Num " + (int)(k - KeyCode.Keypad0);
        return k.ToString();
    }

    /// <summary>Teclas que se pueden asignar (teclado; sin ratón, joystick ni ESC).</summary>
    public static bool Assignable(KeyCode k)
    {
        if (k == KeyCode.None || k == KeyCode.Escape) return false;
        if (k >= KeyCode.Mouse0 && k <= KeyCode.Mouse6) return false;
        if (k >= KeyCode.JoystickButton0) return false;
        return true;
    }

    // ---- Atajos globales (en el menú y en la partida) ----
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreateGlobalHotkeys()
    {
        var go = new GameObject("GlobalHotkeys");
        Object.DontDestroyOnLoad(go);
        go.AddComponent<GlobalHotkeys>();
    }

    private class GlobalHotkeys : MonoBehaviour
    {
        private void Update()
        {
            if (TypingInField()) return;
            if (Down(Action.Fullscreen)) ScreenSettings.SetFullscreen(!Screen.fullScreen);
        }
    }

    /// <summary>¿Hay un campo de texto con el cursor (chat, nombre, IP)? Entonces las teclas son para escribir.</summary>
    public static bool TypingInField()
    {
        if (ChatUI.IsTyping) return true;
        var es = EventSystem.current;
        var sel = es != null ? es.currentSelectedGameObject : null;
        if (sel == null) return false;
        var f = sel.GetComponent<TMP_InputField>();
        return f != null && f.isFocused;
    }
}
