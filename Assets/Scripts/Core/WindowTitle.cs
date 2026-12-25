using System;
using System.Collections;
using System.Runtime.InteropServices;
using UnityEngine;

/// <summary>
/// Título de la ventana del juego en Windows: "The Binding of Isaac: Four Souls v1.0".
/// El productName del proyecto va sin ":" (no vale en nombres de carpeta); la ventana sí muestra el título con ":".
/// </summary>
public class WindowTitle : MonoBehaviour
{
    public const string Title = "The Binding of Isaac: Four Souls v1.0";

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(IntPtr hWnd, string text);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        var go = new GameObject("WindowTitle");
        DontDestroyOnLoad(go);
        go.AddComponent<WindowTitle>();
    }

    private IEnumerator Start()
    {
        // La ventana puede tardar unos cuadros en existir / tener el foco: se reintenta unos segundos
        for (int i = 0; i < 20; i++)
        {
            IntPtr h = GetActiveWindow();
            if (h == IntPtr.Zero)
            {
                try { h = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle; } catch { }
            }
            if (h != IntPtr.Zero && SetWindowTextW(h, Title)) yield break;
            yield return new WaitForSecondsRealtime(0.5f);
        }
    }
#endif
}
