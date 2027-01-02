using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Tabla "Acción — Tecla" (sin bordes) de Opciones → Controles. Al hacer clic en una fila sale un aviso
/// "Presione una tecla para asignar"; la tecla que se presione queda asignada (ESC cancela). Si ya la usaba otra acción,
/// esa se queda sin tecla.
/// </summary>
public class ControlsTable : MonoBehaviour
{
    private TMP_FontAsset _font;
    private Material _outline;
    private float _fontSize;
    private readonly List<(KeyBindings.Action action, TMP_Text key)> _rows = new List<(KeyBindings.Action, TMP_Text)>();
    private GameObject _popup;
    private KeyBindings.Action _capturingAction;
    private int _openedFrame;

    /// <summary>¿Está abierto el aviso de "presione una tecla"? (ESC lo cancela: los menús no deben reaccionar a esa tecla)</summary>
    public static bool AnyCapturing => KeyBindings.Capturing;

    public static ControlsTable Create(RectTransform parent, Vector2 anchorMin, Vector2 anchorMax, float width, TMP_FontAsset font, Material outline, float fontSize)
    {
        var go = new GameObject("ControlsTable", typeof(RectTransform), typeof(VerticalLayoutGroup));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = new Vector2(0.5f, anchorMin.y); rt.anchorMax = new Vector2(0.5f, anchorMax.y);
        rt.sizeDelta = new Vector2(width, 0f);
        rt.anchoredPosition = Vector2.zero;
        var vl = go.GetComponent<VerticalLayoutGroup>();
        vl.childAlignment = TextAnchor.UpperCenter;
        vl.childControlHeight = true; vl.childControlWidth = true;
        vl.childForceExpandHeight = false; vl.childForceExpandWidth = true;
        vl.spacing = 2f;
        var t = go.AddComponent<ControlsTable>();
        t._font = font; t._outline = outline; t._fontSize = fontSize;
        foreach (var info in KeyBindings.All) t.AddRow(rt, info);
        t.Refresh();
        return t;
    }

    private void AddRow(RectTransform parent, KeyBindings.Info info)
    {
        var go = new GameObject("Row_" + info.action, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        go.GetComponent<LayoutElement>().preferredHeight = _fontSize * 1.5f;
        var img = go.GetComponent<Image>();
        img.color = new Color(1f, 1f, 1f, 0f); // tabla invisible: solo recibe el clic
        var name = NewText(rt, info.label, _fontSize, TextAlignmentOptions.Left);
        name.rectTransform.anchorMin = new Vector2(0f, 0f); name.rectTransform.anchorMax = new Vector2(0.66f, 1f);
        name.rectTransform.offsetMin = new Vector2(12f, 0f); name.rectTransform.offsetMax = Vector2.zero;
        name.color = new Color(0.85f, 0.85f, 0.85f);
        name.enableAutoSizing = true; // textos largos se achican para no pisar la tecla
        name.fontSizeMin = 14f; name.fontSizeMax = _fontSize;
        var key = NewText(rt, "", _fontSize, TextAlignmentOptions.Right);
        key.rectTransform.anchorMin = new Vector2(0.66f, 0f); key.rectTransform.anchorMax = new Vector2(1f, 1f);
        key.rectTransform.offsetMin = Vector2.zero; key.rectTransform.offsetMax = new Vector2(-12f, 0f);
        var hover = go.AddComponent<MenuOptionHover>();
        hover.label = key;
        var btn = go.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        var nav = btn.navigation; nav.mode = Navigation.Mode.None; btn.navigation = nav;
        var a = info.action;
        btn.onClick.AddListener(() => { AudioManager.Play("click", 0.8f, 0.03f); OpenCapture(a); });
        _rows.Add((a, key));
    }

    private void OnEnable() => Refresh();
    private void OnDisable() => CloseCapture();
    private void OnDestroy() => CloseCapture();

    public void Refresh()
    {
        foreach (var (action, key) in _rows)
        {
            if (key == null) continue;
            var k = KeyBindings.Get(action);
            key.text = KeyBindings.KeyName(k);
            key.color = k == KeyCode.None ? new Color(1f, 0.45f, 0.4f) : Color.white;
        }
    }

    public void ResetDefaults()
    {
        KeyBindings.ResetDefaults();
        Refresh();
    }

    // ---- Aviso "Presione una tecla para asignar" ----

    private void OpenCapture(KeyBindings.Action action)
    {
        CloseCapture();
        var canvas = GetComponentInParent<Canvas>();
        if (canvas == null) return;
        _capturingAction = action;
        _openedFrame = Time.frameCount;

        var go = new GameObject("KeyCapturePopup", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        var rt = (RectTransform)go.transform;
        rt.SetParent(canvas.rootCanvas.transform, false);
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
        var c = go.GetComponent<Canvas>();
        c.overrideSorting = true;
        c.sortingLayerID = canvas.sortingLayerID;
        c.sortingOrder = canvas.sortingOrder + 200; // encima del menú que lo abrió
        go.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f); // tapa los clics del menú de atrás
        var cg = go.GetComponent<CanvasGroup>();
        cg.alpha = 0f;
        cg.DOFade(1f, 0.12f).SetUpdate(true);

        var box = new GameObject("Box", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Outline));
        var br = (RectTransform)box.transform;
        br.SetParent(rt, false);
        br.anchorMin = br.anchorMax = new Vector2(0.5f, 0.5f);
        br.sizeDelta = new Vector2(760f, 240f);
        box.GetComponent<Image>().color = new Color(0.06f, 0.05f, 0.05f, 0.97f);
        var ol = box.GetComponent<Outline>();
        ol.effectColor = new Color(1f, 1f, 1f, 0.55f);
        ol.effectDistance = new Vector2(2f, -2f);
        string actionLabel = "";
        foreach (var i in KeyBindings.All) if (i.action == action) actionLabel = i.label;
        var t = NewText(br, $"Presione una tecla para asignar\n<size=60%><color=#ffd633>{actionLabel}</color></size>\n<size=50%><color=#bbbbbb>Esc para cancelar</color></size>", 46f, TextAlignmentOptions.Center);
        t.rectTransform.anchorMin = Vector2.zero; t.rectTransform.anchorMax = Vector2.one;
        t.rectTransform.offsetMin = new Vector2(20f, 10f); t.rectTransform.offsetMax = new Vector2(-20f, -10f);
        t.textWrappingMode = TextWrappingModes.Normal;

        _popup = go;
        KeyBindings.Capturing = true;
    }

    private void CloseCapture()
    {
        if (_popup != null) Destroy(_popup);
        _popup = null;
        if (KeyBindings.Capturing) KeyBindings.Capturing = false;
        s_escConsumedFrame = Time.frameCount; // el ESC que canceló no cierra también el menú
    }

    private static int s_escConsumedFrame = -10;
    /// <summary>¿Se acaba de usar ESC para cancelar la asignación? (los menús ignoran ese ESC)</summary>
    public static bool EscConsumedThisFrame => Time.frameCount - s_escConsumedFrame <= 1;

    private static KeyCode[] s_allKeys;

    private void Update()
    {
        if (_popup == null || Time.frameCount == _openedFrame) return; // el clic que abrió el aviso no cuenta
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            AudioManager.Play("click", 0.6f, 0.03f);
            CloseCapture();
            return;
        }
        if (!Input.anyKeyDown) return;
        if (s_allKeys == null) s_allKeys = (KeyCode[])System.Enum.GetValues(typeof(KeyCode));
        foreach (var k in s_allKeys)
        {
            if (!KeyBindings.Assignable(k) || !Input.GetKeyDown(k)) continue;
            KeyBindings.Set(_capturingAction, k);
            AudioManager.Play("click", 0.9f, 0.03f);
            CloseCapture();
            Refresh();
            return;
        }
    }

    private TextMeshProUGUI NewText(Transform parent, string text, float size, TextAlignmentOptions align)
    {
        var go = new GameObject("Text", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (_font != null) t.font = _font;
        if (_outline != null) t.fontSharedMaterial = _outline;
        t.text = text;
        t.fontSize = size;
        t.color = Color.white;
        t.alignment = align;
        t.verticalAlignment = VerticalAlignmentOptions.Middle;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Overflow;
        t.raycastTarget = false;
        return t;
    }
}
