using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Resolución de la ventana: lista de tamaños disponibles, guardado en PlayerPrefs y cambio de pantalla completa respetando la
/// resolución elegida (antes, al salir de pantalla completa la ventana quedaba del tamaño del monitor).
/// </summary>
public static class ScreenSettings
{
    private const string PrefW = "res_w", PrefH = "res_h";

    /// <summary>¿Es 16:9? El tablero está pensado para esa proporción: otras (4:3, 5:4, 16:10) recortan la mesa.</summary>
    public static bool Is16x9(Vector2Int r) => r.y > 0 && Mathf.Abs((float)r.x / r.y - 16f / 9f) < 0.02f;

    /// <summary>Tamaños 16:9 disponibles (únicos, de mayor a menor), sin pasar del monitor.</summary>
    public static List<Vector2Int> Options()
    {
        var display = DisplaySize();
        var set = new HashSet<Vector2Int>();
        foreach (var r in Screen.resolutions)
        {
            var v = new Vector2Int(r.width, r.height);
            if (v.x >= 960 && v.x <= display.x && v.y <= display.y && Is16x9(v)) set.Add(v);
        }
        // tamaños comunes 16:9 por si el monitor reporta pocos
        foreach (var c in new[] { new Vector2Int(1280, 720), new Vector2Int(1366, 768), new Vector2Int(1600, 900), new Vector2Int(1920, 1080), new Vector2Int(2560, 1440), new Vector2Int(3840, 2160) })
            if (c.x <= display.x && c.y <= display.y) set.Add(c);
        if (Is16x9(display)) set.Add(display);
        var list = new List<Vector2Int>(set);
        list.Sort((a, b) => a.x != b.x ? b.x.CompareTo(a.x) : b.y.CompareTo(a.y));
        // Casi iguales (1366x768 y 1360x768): una sola por alto, la más ancha
        var unique = new List<Vector2Int>();
        foreach (var r in list) if (!unique.Exists(u => u.y == r.y)) unique.Add(r);
        return unique;
    }

    public static Vector2Int DisplaySize()
    {
        // Tamaño real del monitor: en pantalla completa con otra resolución, Screen.currentResolution devuelve esa (y la
        // lista quedaba solo con la elegida, sin poder volver a una mayor)
        int w = Display.main != null ? Display.main.systemWidth : 0, h = Display.main != null ? Display.main.systemHeight : 0;
        if (w <= 0 || h <= 0) { var d = Screen.currentResolution; w = d.width; h = d.height; }
        return new Vector2Int(Mathf.Max(800, w), Mathf.Max(600, h));
    }

    // Última resolución aplicada por este código (Screen.width/height tarda uno o dos cuadros en reflejar el cambio)
    private static Vector2Int? s_applied;

    /// <summary>La resolución en uso: la última aplicada (al salir de pantalla completa, la de la ventana), o la de la pantalla al empezar.</summary>
    public static Vector2Int Current => s_applied ?? new Vector2Int(Screen.width, Screen.height);

    private static Vector2Int DefaultWindowed()
    {
        var d = DisplaySize();
        var best = new Vector2Int(1280, 720);
        foreach (var o in Options())
            if (o.x <= d.x * 0.8f && o.y <= d.y * 0.8f) { best = o; break; }
        return best;
    }

    public static void SetResolution(Vector2Int r)
    {
        PlayerPrefs.SetInt(PrefW, r.x);
        PlayerPrefs.SetInt(PrefH, r.y);
        PlayerPrefs.Save();
        s_applied = r;
        Screen.SetResolution(r.x, r.y, Screen.fullScreenMode);
    }

    /// <summary>Pantalla completa: usa el tamaño del monitor. Ventana: la resolución elegida (o una por defecto menor que el monitor).</summary>
    public static void SetFullscreen(bool on)
    {
        if (on)
        {
            var d = DisplaySize();
            s_applied = d;
            Screen.SetResolution(d.x, d.y, FullScreenMode.FullScreenWindow);
        }
        else
        {
            int w = PlayerPrefs.GetInt(PrefW, 0), h = PlayerPrefs.GetInt(PrefH, 0);
            var r = w > 0 && h > 0 && Is16x9(new Vector2Int(w, h)) ? new Vector2Int(w, h) : DefaultWindowed();
            var d = DisplaySize();
            if (r.x >= d.x && r.y >= d.y) r = DefaultWindowed(); // del tamaño del monitor no se distingue de pantalla completa
            s_applied = r; // el combo muestra la resolución con la que quedó la ventana
            Screen.SetResolution(r.x, r.y, FullScreenMode.Windowed);
        }
    }

    public static string Text(Vector2Int r) => $"{r.x} x {r.y}";
}

/// <summary>
/// Combo box de resolución con el estilo de los menús: caja oscura con "Resolución: 1280 x 720 ▼"; al hacer clic se despliega
/// la lista (con scroll si no entra) encima de todo; clic fuera la cierra.
/// </summary>
public class ResolutionCombo : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    private TMP_Text _label;
    private Image _box;
    private TMP_FontAsset _font;
    private Material _outline;
    private float _fontSize;
    private GameObject _open;

    private static readonly Color BoxColor = new Color(0f, 0f, 0f, 0.55f);
    private static readonly Color BoxHover = new Color(0.18f, 0.14f, 0.04f, 0.75f);
    private static readonly Color Gold = new Color(1f, 0.84f, 0.2f);

    /// <summary>Fila "Resolución:" (texto normal, como las demás opciones) + caja desplegable solo con el valor.</summary>
    public static ResolutionCombo Create(RectTransform parent, Vector2 anchor, Vector2 boxSize, TMP_FontAsset font, Material outline, float fontSize, float labelSize)
    {
        // El texto "Resolución:" y la caja se centran juntos en la fila
        var row = new GameObject("ResolutionRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
        var rowRt = (RectTransform)row.transform;
        rowRt.SetParent(parent, false);
        rowRt.anchorMin = rowRt.anchorMax = anchor;
        rowRt.sizeDelta = new Vector2(0f, boxSize.y);
        var hl = row.GetComponent<HorizontalLayoutGroup>();
        hl.spacing = 18f;
        hl.childAlignment = TextAnchor.MiddleCenter;
        hl.childControlWidth = true; hl.childControlHeight = true;
        hl.childForceExpandWidth = false; hl.childForceExpandHeight = false;
        row.GetComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

        var labelGo = new GameObject("Label", typeof(RectTransform));
        labelGo.transform.SetParent(rowRt, false);
        var label = labelGo.AddComponent<TextMeshProUGUI>();
        if (font != null) label.font = font;
        if (outline != null) label.fontSharedMaterial = outline;
        label.text = "Resolución:";
        label.fontSize = labelSize;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;

        var go = new GameObject("ResolutionCombo", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Outline), typeof(LayoutElement));
        var rt = (RectTransform)go.transform;
        rt.SetParent(rowRt, false);
        var le = go.GetComponent<LayoutElement>();
        le.preferredWidth = boxSize.x; le.preferredHeight = boxSize.y;
        var c = go.AddComponent<ResolutionCombo>();
        c._font = font; c._outline = outline; c._fontSize = fontSize;
        c._box = go.GetComponent<Image>();
        c._box.color = BoxColor;
        var ol = go.GetComponent<Outline>();
        ol.effectColor = new Color(1f, 1f, 1f, 0.55f);
        ol.effectDistance = new Vector2(2f, -2f);

        c._label = c.NewText(rt, "", fontSize);
        var lr = c._label.rectTransform;
        lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
        lr.offsetMin = new Vector2(14f, 0f); lr.offsetMax = new Vector2(-54f, 0f);
        c._label.alignment = TextAlignmentOptions.Center;

        // triángulo hacia abajo del combo (generado en código: la fuente no tiene el glifo)
        var arrowGo = new GameObject("Arrow", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var ar = (RectTransform)arrowGo.transform;
        ar.SetParent(rt, false);
        ar.anchorMin = ar.anchorMax = new Vector2(1f, 0.5f);
        ar.sizeDelta = new Vector2(fontSize * 0.62f, fontSize * 0.42f);
        ar.anchoredPosition = new Vector2(-26f, 0f);
        var arrowImg = arrowGo.GetComponent<Image>();
        arrowImg.sprite = UiShapes.TriangleDown();
        arrowImg.color = Color.white;
        arrowImg.raycastTarget = false;

        c.Refresh();
        return c;
    }

    private void OnEnable() => Refresh();
    private void OnDisable() => Close();
    private void OnDestroy() => Close();

    public void Refresh()
    {
        if (_label != null) _label.text = ScreenSettings.Text(ScreenSettings.Current);
    }

    public void OnPointerEnter(PointerEventData e) { if (_box != null) _box.DOColor(BoxHover, 0.12f).SetUpdate(true); AudioManager.Play("option_down", 0.9f, 0.02f, 0.03f); }
    public void OnPointerExit(PointerEventData e) { if (_box != null) _box.DOColor(BoxColor, 0.15f).SetUpdate(true); }

    public void OnPointerClick(PointerEventData e)
    {
        AudioManager.Play("click", 0.8f, 0.03f);
        if (_open != null) Close(); else Open();
    }

    private void Close()
    {
        if (_open != null) Destroy(_open);
        _open = null;
    }

    private void Open()
    {
        var canvas = GetComponentInParent<Canvas>();
        if (canvas == null) return;
        var root = (RectTransform)canvas.rootCanvas.transform;
        var self = (RectTransform)transform;

        // Bloqueador invisible a pantalla completa: clic fuera de la lista la cierra
        var blocker = new GameObject("ResolutionComboBlocker", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        var br = (RectTransform)blocker.transform;
        br.SetParent(root, false);
        // Canvas propio por encima del menú que lo abrió (el menú de pausa tiene su propio orden de dibujado)
        var bc = blocker.GetComponent<Canvas>();
        bc.overrideSorting = true;
        bc.sortingLayerID = canvas.sortingLayerID;
        bc.sortingOrder = canvas.sortingOrder + 100;
        br.anchorMin = Vector2.zero; br.anchorMax = Vector2.one; br.offsetMin = br.offsetMax = Vector2.zero;
        br.SetAsLastSibling();
        blocker.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.001f);
        var bb = blocker.GetComponent<Button>();
        bb.transition = Selectable.Transition.None;
        bb.onClick.AddListener(Close);
        _open = blocker;

        var options = ScreenSettings.Options();
        var current = ScreenSettings.Current;
        float itemH = _fontSize * 1.55f;
        float width = self.rect.width;
        int visible = Mathf.Min(options.Count, 7);
        float listH = visible * itemH + 8f;

        // La lista, pegada debajo del combo (o encima si no entra)
        var list = new GameObject("List", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Outline), typeof(ScrollRect), typeof(RectMask2D));
        var lr = (RectTransform)list.transform;
        lr.SetParent(br, false);
        lr.pivot = new Vector2(0.5f, 1f);
        lr.anchorMin = lr.anchorMax = new Vector2(0.5f, 0.5f);
        lr.sizeDelta = new Vector2(width, listH);
        Vector3 bottomCenter = self.TransformPoint(new Vector3(self.rect.center.x, self.rect.yMin, 0f));
        Vector3 topCenter = self.TransformPoint(new Vector3(self.rect.center.x, self.rect.yMax, 0f));
        Vector2 local = br.InverseTransformPoint(bottomCenter);
        if (local.y - listH < br.rect.yMin + 10f) // no entra abajo: se abre hacia arriba
        {
            lr.pivot = new Vector2(0.5f, 0f);
            local = br.InverseTransformPoint(topCenter);
        }
        lr.anchoredPosition = local;
        list.GetComponent<Image>().color = new Color(0.06f, 0.05f, 0.05f, 0.96f);
        var ol = list.GetComponent<Outline>();
        ol.effectColor = new Color(1f, 1f, 1f, 0.55f);
        ol.effectDistance = new Vector2(2f, -2f);

        var content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        var cr = (RectTransform)content.transform;
        cr.SetParent(lr, false);
        cr.anchorMin = new Vector2(0f, 1f); cr.anchorMax = new Vector2(1f, 1f);
        cr.pivot = new Vector2(0.5f, 1f);
        cr.offsetMin = cr.offsetMax = Vector2.zero;
        var vl = content.GetComponent<VerticalLayoutGroup>();
        vl.padding = new RectOffset(4, 4, 4, 4);
        vl.childControlHeight = true; vl.childControlWidth = true;
        vl.childForceExpandHeight = false; vl.childForceExpandWidth = true;
        content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var sr = list.GetComponent<ScrollRect>();
        sr.content = cr;
        sr.horizontal = false;
        sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped;
        sr.scrollSensitivity = itemH * 0.5f;
        sr.viewport = lr;

        int currentIndex = -1;
        for (int i = 0; i < options.Count; i++)
        {
            var r = options[i];
            bool isCurrent = r == current;
            if (isCurrent) currentIndex = i;
            var item = new GameObject("Item_" + ScreenSettings.Text(r), typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
            var ir = (RectTransform)item.transform;
            ir.SetParent(cr, false);
            item.GetComponent<LayoutElement>().preferredHeight = itemH;
            var img = item.GetComponent<Image>();
            img.color = isCurrent ? new Color(1f, 0.84f, 0.2f, 0.18f) : new Color(1f, 1f, 1f, 0f);
            var t = NewText(ir, ScreenSettings.Text(r), _fontSize * 0.9f);
            t.alignment = TextAlignmentOptions.Center;
            t.rectTransform.anchorMin = Vector2.zero; t.rectTransform.anchorMax = Vector2.one;
            t.rectTransform.offsetMin = t.rectTransform.offsetMax = Vector2.zero;
            if (isCurrent) t.color = Gold;
            var hover = item.AddComponent<MenuOptionHover>();
            hover.label = t;
            var btn = item.GetComponent<Button>();
            btn.transition = Selectable.Transition.None;
            var nav = btn.navigation; nav.mode = Navigation.Mode.None; btn.navigation = nav;
            var chosen = r;
            btn.onClick.AddListener(() =>
            {
                AudioManager.Play("click", 0.8f, 0.03f);
                ScreenSettings.SetResolution(chosen);
                Close();
                Refresh();
            });
        }

        // que la resolución actual quede a la vista
        Canvas.ForceUpdateCanvases();
        if (currentIndex >= 0 && options.Count > visible)
            sr.verticalNormalizedPosition = 1f - Mathf.Clamp01((currentIndex - visible / 2f + 0.5f) / (options.Count - visible));
    }

    private TextMeshProUGUI NewText(Transform parent, string text, float size)
    {
        var go = new GameObject("Text", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (_font != null) t.font = _font;
        if (_outline != null) t.fontSharedMaterial = _outline;
        t.text = text;
        t.fontSize = size;
        t.color = Color.white;
        t.alignment = TextAlignmentOptions.Left;
        t.verticalAlignment = VerticalAlignmentOptions.Middle;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.raycastTarget = false;
        return t;
    }
}
