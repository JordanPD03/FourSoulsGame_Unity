using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// Archivos de partidas guardadas: Application.persistentDataPath/saves/. Un archivo por partida (save_{gameId}.json): el
/// autoguardado de cada turno y el guardado manual lo sobrescriben. También guarda el ID de esta PC.
/// </summary>
public static class SaveFiles
{
    public const string AutoFileName = "auto.json";

    public static string Folder
    {
        get
        {
            var dir = Path.Combine(Application.persistentDataPath, "saves");
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch (Exception e) { Debug.LogWarning($"[SaveFiles] No se pudo crear {dir}: {e.Message}"); }
            return dir;
        }
    }

    /// <summary>Último archivo escrito en esta sesión (manual o autoguardado) y su contenido comparable (sin la cabecera).</summary>
    public static string LastSavePath { get; set; }
    public static string LastSavedBody { get; set; }

    public static string ToJson(GameSnapshot snap) => JsonUtility.ToJson(snap);

    public static GameSnapshot FromJson(string json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonUtility.FromJson<GameSnapshot>(json); }
        catch (Exception e) { Debug.LogWarning($"[SaveFiles] Guardado ilegible: {e.Message}"); return null; }
    }

    /// <summary>Escribe la foto (primero a un temporal, para no dejar un archivo a medias si algo falla). Devuelve la ruta.</summary>
    public static string Write(GameSnapshot snap, bool auto)
    {
        if (snap == null) return null;
        snap.autosave = auto;
        snap.savedAt = DateTime.Now.ToString("dd-MM-yyyy HH:mm");
        // Un solo archivo por partida (autoguardado y guardado manual lo sobrescriben); una partida nueva crea otro
        string name = !string.IsNullOrEmpty(snap.gameId) ? $"save_{snap.gameId}.json" : $"save_{DateTime.Now:yyyyMMdd_HHmmss}.json";
        string path = Path.Combine(Folder, name);
        try
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, ToJson(snap));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
            LastSavePath = path;
            Debug.Log($"[SaveFiles] Partida guardada en {path}");
            return path;
        }
        catch (Exception e)
        {
            Debug.LogError($"[SaveFiles] No se pudo guardar la partida: {e.Message}");
            return null;
        }
    }

    public static GameSnapshot Read(string path)
    {
        try { return File.Exists(path) ? FromJson(File.ReadAllText(path)) : null; }
        catch (Exception e) { Debug.LogWarning($"[SaveFiles] No se pudo leer {path}: {e.Message}"); return null; }
    }

    public static string ReadText(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; } catch { return null; }
    }

    /// <summary>Guardados válidos, del más reciente al más viejo (el autoguardado primero si es el más reciente).</summary>
    public static List<SaveInfo> List()
    {
        var list = new List<SaveInfo>();
        try
        {
            foreach (var file in Directory.GetFiles(Folder, "*.json"))
            {
                var snap = Read(file);
                if (snap == null || snap.players == null || snap.players.Count == 0) continue;
                list.Add(new SaveInfo { path = file, fileName = Path.GetFileName(file), snap = snap, writeTime = File.GetLastWriteTime(file) });
            }
        }
        catch (Exception e) { Debug.LogWarning($"[SaveFiles] No se pudo listar los guardados: {e.Message}"); }
        list.Sort((a, b) => b.writeTime.CompareTo(a.writeTime));
        return list;
    }

    public static void Delete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (Exception e) { Debug.LogWarning($"[SaveFiles] No se pudo borrar {path}: {e.Message}"); }
    }

    // ---------------- ID de esta PC ----------------

    private static string s_machineId;

    /// <summary>Identificador de esta PC (se crea una vez y queda guardado). Con él se reconoce a cada jugador al cargar o reconectar.</summary>
    public static string MachineId
    {
        get
        {
            if (!string.IsNullOrEmpty(s_machineId)) return s_machineId;
            // Para probar varias ventanas en una misma PC: "-machineid NOMBRE" en la línea de comandos fuerza otro ID,
            // y el editor de Unity usa su propio archivo (así editor y juego compilado cuentan como PCs distintas)
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], "-machineid", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(args[i + 1]))
                    return s_machineId = "cmd_" + args[i + 1].Trim();
            string path = Path.Combine(Application.persistentDataPath, Application.isEditor ? "machine_id_editor.txt" : "machine_id.txt");
            try
            {
                if (File.Exists(path)) s_machineId = File.ReadAllText(path).Trim();
                if (string.IsNullOrEmpty(s_machineId))
                {
                    s_machineId = Guid.NewGuid().ToString("N");
                    File.WriteAllText(path, s_machineId);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SaveFiles] No se pudo leer/crear el ID de la PC: {e.Message}");
                if (string.IsNullOrEmpty(s_machineId)) s_machineId = Guid.NewGuid().ToString("N");
            }
            return s_machineId;
        }
    }
}
