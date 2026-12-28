using System;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Restock: selección MÚLTIPLE de objetos de la tienda en el tablero. Cada clic marca/desmarca el objeto con el icono de
/// Restock; el botón "Terminar" del centro de la pantalla confirma. onDone recibe una máscara de bits sobre 'slots'
/// (bit i = slots[i] elegido; 0 = ninguno).
/// </summary>
public static class ShopMultiPicker
{
    private static List<int> _slots;
    private static int _mask;
    private static Action<int> _onDone;
    private static string _prompt;
    private static readonly Dictionary<int, GameObject> _icons = new Dictionary<int, GameObject>();
    private static GameObject _buttonRoot;
    private static TextMeshProUGUI _buttonLabel;
    private static Sprite _iconSprite;
    // Escala original de cada espacio: el resaltado (pulso) escala el espacio y al reabrir la selección se tomaba la escala
    // a medio pulso como base, así que la carta (y su icono) crecía con cada clic
    private static readonly Dictionary<Transform, Vector3> _origScales = new Dictionary<Transform, Vector3>();

    public static bool IsActive => _onDone != null;

    public static bool Begin(List<int> slots, string prompt, Action<int> onDone)
    {
        CancelIfActive();
        if (slots == null || slots.Count == 0 || TreasureShopManager.Instance == null) return false;
        _slots = new List<int>(slots);
        _mask = 0;
        _onDone = onDone;
        _prompt = prompt;
        _origScales.Clear();
        foreach (var s in _slots)
        {
            var slot = TreasureShopManager.Instance.GetSlot(s);
            if (slot != null && !_origScales.ContainsKey(slot.transform)) _origScales[slot.transform] = slot.transform.localScale;
        }
        BuildButton();
        RefreshButton();
        if (!Next()) { CancelIfActive(); return false; }
        return true;
    }

    /// <summary>Vuelve a abrir la selección en el tablero (ItemBoardPicker elige uno; cada elección marca/desmarca y reabre).</summary>
    private static bool Next()
    {
        bool ok = ItemBoardPicker.Begin(new List<KeyValuePair<PlayerData, CardData>>(), _prompt, OnPicked, _slots, canCancel: true);
        if (ok && TargetingManager.Instance != null) TargetingManager.Instance.cancelHintLabel = "Terminar"; // leyenda: clic derecho = terminar con lo marcado
        return ok;
    }

    private static void OnPicked(int i)
    {
        if (_onDone == null) return;
        if (i < 0) { Finish(); return; } // clic derecho: terminar con lo marcado
        if (i >= _slots.Count) { if (GameManager.Instance != null) GameManager.Instance.StartCoroutine(NextLater()); return; }
        _mask ^= 1 << i;
        SetIcon(i, (_mask & (1 << i)) != 0);
        RefreshButton();
        // Reabrir en el frame siguiente: el TargetingManager termina su selección DESPUÉS de este callback y cerraría la nueva
        if (GameManager.Instance != null) GameManager.Instance.StartCoroutine(NextLater());
        else Next();
    }

    private static System.Collections.IEnumerator NextLater()
    {
        yield return null;
        if (_onDone != null && !ItemBoardPicker.IsActive) { RestoreScales(); Next(); }
    }

    private static void Finish()
    {
        var cb = _onDone;
        int mask = _mask;
        Cleanup();
        cb?.Invoke(mask);
    }

    /// <summary>Cierra sin responder (el servidor ya cerró la consulta).</summary>
    public static void CancelIfActive()
    {
        if (_onDone == null && _buttonRoot == null && _icons.Count == 0) return;
        Cleanup();
    }

    private static void RestoreScales()
    {
        foreach (var kv in _origScales)
        {
            if (kv.Key == null) continue;
            kv.Key.DOKill();
            kv.Key.localScale = kv.Value;
        }
    }

    private static void Cleanup()
    {
        _onDone = null;
        ItemBoardPicker.CancelIfActive();
        RestoreScales();
        _origScales.Clear();
        foreach (var kv in _icons) if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
        _icons.Clear();
        if (_buttonRoot != null) UnityEngine.Object.Destroy(_buttonRoot);
        _buttonRoot = null;
        _buttonLabel = null;
        _slots = null;
        _mask = 0;
    }

    // ---------------------------------------------------------------- Icono sobre el objeto

    private static Sprite IconSprite()
    {
        if (_iconSprite == null) _iconSprite = Resources.Load<Sprite>("Elementos/icon_restock");
        return _iconSprite;
    }

    private static void SetIcon(int i, bool on)
    {
        if (_icons.TryGetValue(i, out var old) && old != null) UnityEngine.Object.Destroy(old);
        _icons.Remove(i);
        if (!on) return;
        var slot = TreasureShopManager.Instance != null ? TreasureShopManager.Instance.GetSlot(_slots[i]) : null;
        var sr = slot != null ? slot.treasureRenderer : null;
        var sprite = IconSprite();
        if (sr == null || sprite == null) return;
        var go = new GameObject("RestockMark");
        go.transform.SetParent(slot.transform, true);
        var b = sr.bounds;
        go.transform.position = new Vector3(b.center.x, b.center.y, sr.transform.position.z - 0.5f);
        go.transform.rotation = Quaternion.identity;
        float want = Mathf.Min(b.size.x, b.size.y) * 0.7f;
        float have = Mathf.Max(sprite.bounds.size.x, sprite.bounds.size.y);
        float k = have > 0f ? want / have : 1f;
        var ls = slot.transform.lossyScale;
        go.transform.localScale = new Vector3(k / Mathf.Max(0.0001f, Mathf.Abs(ls.x)), k / Mathf.Max(0.0001f, Mathf.Abs(ls.y)), 1f);
        var icon = go.AddComponent<SpriteRenderer>();
        icon.sprite = sprite;
        icon.sortingLayerID = sr.sortingLayerID;
        icon.sortingOrder = sr.sortingOrder + 25;
        _icons[i] = go;
    }

    // ---------------------------------------------------------------- Botón "Terminar"

    private static void BuildButton()
    {
        if (_buttonRoot != null) return;
        _buttonRoot = new GameObject("RestockDoneCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = _buttonRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 600; // encima del HUD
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
        int n = 0;
        for (int m = _mask; m != 0; m &= m - 1) n++;
        _buttonLabel.text = n == 0 ? "Terminar" : $"Terminar ({n})";
    }
}
