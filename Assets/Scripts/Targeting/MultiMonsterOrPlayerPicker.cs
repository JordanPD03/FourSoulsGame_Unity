using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Selección de VARIOS monstruos y/o jugadores a la vez en el tablero (Hemoptysis: hasta 2). Cada clic marca/desmarca;
/// al llegar al máximo se confirma solo; el botón "Terminar" (o clic derecho) confirma con lo marcado.
/// onDone recibe la lista de índices (0..15 espacios de monstruo, 16 + playerId jugadores).
/// </summary>
public static class MultiMonsterOrPlayerPicker
{
    private static Action<List<int>> _onDone;
    private static bool[] _enabled;
    private static string _prompt;
    private static int _max;
    private static readonly List<int> _chosen = new List<int>();
    private static readonly Dictionary<int, GameObject> _marks = new Dictionary<int, GameObject>();
    private static GameObject _buttonRoot;
    private static TextMeshProUGUI _buttonLabel;
    private static Sprite _markSprite;

    public static bool IsActive => _onDone != null;

    public static bool Begin(string prompt, int max, bool[] enabled, Action<List<int>> onDone)
    {
        CancelIfActive();
        if (TargetingManager.Instance == null) return false;
        _prompt = prompt; _max = Mathf.Max(1, max); _enabled = enabled; _onDone = onDone;
        _chosen.Clear();
        BuildButton();
        RefreshButton();
        Next();
        return true;
    }

    private static bool Allowed(int i) => i >= 0 && (_enabled == null || (i < _enabled.Length && _enabled[i]));

    private static void Next()
    {
        if (_onDone == null) return;
        if (!MonsterOrPlayerBoardPicker.Begin(_prompt, OnPicked, _enabled)) { Finish(); return; }
        if (TargetingManager.Instance != null) TargetingManager.Instance.cancelHintLabel = "Terminar";
    }

    private static void OnPicked(int idx)
    {
        if (_onDone == null) return;
        if (idx < 0) { Finish(); return; } // clic derecho: terminar con lo marcado
        if (Allowed(idx))
        {
            if (_chosen.Remove(idx)) SetMark(idx, false);
            else { _chosen.Add(idx); SetMark(idx, true); }
            RefreshButton();
            if (_chosen.Count >= _max) { Finish(); return; }
        }
        // Reabrir en el frame siguiente: el TargetingManager cierra su selección después de este callback
        if (GameManager.Instance != null) GameManager.Instance.StartCoroutine(NextLater());
        else Next();
    }

    private static System.Collections.IEnumerator NextLater()
    {
        yield return null;
        if (_onDone != null && !MonsterOrPlayerBoardPicker.IsActive) Next();
    }

    private static void Finish()
    {
        var cb = _onDone;
        var list = new List<int>(_chosen);
        Cleanup();
        cb?.Invoke(list);
    }

    /// <summary>Cierra sin responder (el servidor ya cerró la consulta).</summary>
    public static void CancelIfActive()
    {
        if (_onDone == null && _buttonRoot == null && _marks.Count == 0) return;
        Cleanup();
    }

    private static void Cleanup()
    {
        _onDone = null;
        MonsterOrPlayerBoardPicker.CancelIfActive();
        foreach (var kv in _marks) if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
        _marks.Clear();
        _chosen.Clear();
        if (_buttonRoot != null) UnityEngine.Object.Destroy(_buttonRoot);
        _buttonRoot = null; _buttonLabel = null; _enabled = null;
    }

    // ---------------------------------------------------------------- Marca sobre el elegido

    private static SpriteRenderer RendererOf(int idx)
    {
        if (idx < 16)
        {
            var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
            if (all == null || idx >= all.Count || all[idx] == null) return null;
            SpriteRenderer best = null; float area = 0f;
            foreach (var sr in all[idx].GetComponentsInChildren<SpriteRenderer>())
            {
                if (sr == null || !sr.enabled || sr.sprite == null) continue;
                float a = sr.bounds.size.x * sr.bounds.size.y;
                if (a > area) { area = a; best = sr; }
            }
            return best;
        }
        var reg = UIRegistry.Instance;
        return reg != null && reg.TryGetPlayerBoard(idx - 16, out var board) && board != null ? board.characterCardRenderer : null;
    }

    private static void SetMark(int idx, bool on)
    {
        if (_marks.TryGetValue(idx, out var old) && old != null) UnityEngine.Object.Destroy(old);
        _marks.Remove(idx);
        if (!on) return;
        var sr = RendererOf(idx);
        if (_markSprite == null) _markSprite = Resources.Load<Sprite>("Elementos/Icon_Large_HeartFull_WhiteOutline");
        if (sr == null || _markSprite == null) return;
        var go = new GameObject("HemoptysisMark");
        go.transform.SetParent(sr.transform, true);
        var b = sr.bounds;
        go.transform.position = new Vector3(b.center.x, b.center.y, sr.transform.position.z - 0.5f);
        go.transform.rotation = Quaternion.identity;
        float want = Mathf.Min(b.size.x, b.size.y) * 0.55f;
        float have = Mathf.Max(_markSprite.bounds.size.x, _markSprite.bounds.size.y);
        float k = have > 0f ? want / have : 1f;
        var ls = sr.transform.lossyScale;
        go.transform.localScale = new Vector3(k / Mathf.Max(0.0001f, Mathf.Abs(ls.x)), k / Mathf.Max(0.0001f, Mathf.Abs(ls.y)), 1f);
        var icon = go.AddComponent<SpriteRenderer>();
        icon.sprite = _markSprite;
        icon.sortingLayerID = sr.sortingLayerID;
        icon.sortingOrder = sr.sortingOrder + 25;
        _marks[idx] = go;
    }

    // ---------------------------------------------------------------- Botón "Terminar"

    private static void BuildButton()
    {
        if (_buttonRoot != null) return;
        _buttonRoot = new GameObject("MultiTargetDoneCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = _buttonRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 600;
        var scaler = _buttonRoot.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        var btnGO = new GameObject("Done", typeof(RectTransform), typeof(Image), typeof(Button));
        var rt = btnGO.GetComponent<RectTransform>();
        rt.SetParent(_buttonRoot.transform, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(300, 90);
        var img = btnGO.GetComponent<Image>();
        var bg = Resources.Load<Sprite>("Elementos/IconButton_Large_Green_Rounded");
        if (bg != null) { img.sprite = bg; img.type = Image.Type.Sliced; }
        else img.color = new Color(0.2f, 0.65f, 0.35f, 1f);
        btnGO.GetComponent<Button>().onClick.AddListener(() => { if (_onDone != null) Finish(); });

        var txtGO = new GameObject("Label", typeof(RectTransform));
        var trt = txtGO.GetComponent<RectTransform>();
        trt.SetParent(rt, false);
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(10, 8); trt.offsetMax = new Vector2(-10, -8);
        _buttonLabel = txtGO.AddComponent<TextMeshProUGUI>();
        _buttonLabel.alignment = TextAlignmentOptions.Center;
        _buttonLabel.fontStyle = FontStyles.Bold;
        _buttonLabel.enableAutoSizing = true;
        _buttonLabel.fontSizeMin = 18; _buttonLabel.fontSizeMax = 34;
        _buttonLabel.color = Color.white;
        _buttonLabel.raycastTarget = false;
    }

    private static void RefreshButton()
    {
        if (_buttonLabel == null) return;
        _buttonLabel.text = _chosen.Count == 0 ? "Terminar" : $"Terminar ({_chosen.Count}/{_max})";
    }
}
