using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Botón de menú (hamburguesa) junto al temporizador. Al pasar el mouse despliega hacia abajo los botones que estén
/// disponibles (cadena, almas bonus...), para que no tapen el tablero de ningún jugador.
/// Atajos: mantener Tab muestra el panel de almas bonus; E abre / oculta el panel de la cadena.
/// </summary>
public class HudMenuUI : MonoBehaviour
{
    /// <summary>Posición del botón (arriba al centro, a la izquierda del temporizador).</summary>
    private static readonly Vector2 ButtonPos = new Vector2(-245f, -52f);
    private const float ButtonSize = 80f, ItemSize = 80f;

    private static HudMenuUI s_instance;
    private Canvas _canvas;
    private RectTransform _button, _list, _capsule;
    private CanvasGroup _capsuleGroup;
    private static Sprite s_capsuleSprite;
    private CanvasGroup _listGroup;
    private Image _bg, _dot, _greenDot;
    private float _lastHover = -10f;
    private bool _open;

    /// <summary>Mete un botón del HUD en el menú desplegable (order: posición en la lista, de arriba abajo).</summary>
    public static void Dock(RectTransform item, int order, Canvas canvas)
    {
        if (item == null || canvas == null) return;
        if (s_instance == null) s_instance = new GameObject("HudMenuUI").AddComponent<HudMenuUI>();
        s_instance.Build(canvas.rootCanvas);
        item.SetParent(s_instance._list, false);
        item.anchorMin = item.anchorMax = new Vector2(0.5f, 1f);
        item.pivot = new Vector2(0.5f, 0.5f);
        item.sizeDelta = new Vector2(ItemSize, ItemSize);
        item.localScale = Vector3.one;
        item.gameObject.AddComponent<LayoutElement>().ignoreLayout = false;
        // Orden estable: cada uno guarda su número en el nombre
        item.name = $"{order:00}_{item.name}";
        var children = new System.Collections.Generic.List<Transform>();
        foreach (Transform c in s_instance._list) children.Add(c);
        children.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        for (int i = 0; i < children.Count; i++) children[i].SetSiblingIndex(i);
    }

    public static bool IsDocked(RectTransform item) => s_instance != null && item != null && item.parent == s_instance._list;

    /// <summary>Con el menú cerrado, las cosas que "vuelan hacia un botón" van hacia la hamburguesa.</summary>
    public static RectTransform VisibleAnchorFor(RectTransform item)
    {
        if (!IsDocked(item) || s_instance._open) return item;
        return s_instance._button;
    }

    public static void Punch()
    {
        if (s_instance == null || s_instance._button == null) return;
        s_instance._button.DOKill(true);
        s_instance._button.DOPunchScale(Vector3.one * 0.3f, 0.45f, 7, 0.6f);
    }

    private void OnDestroy() { if (s_instance == this) s_instance = null; }

    private void Build(Canvas canvas)
    {
        if (_canvas != null) return;
        _canvas = canvas;

        // Cápsula oscura detrás del botón y de la lista: se estira hacia abajo al desplegar
        var capGo = new GameObject("HudMenuCapsule", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        _capsule = capGo.GetComponent<RectTransform>();
        _capsule.SetParent(canvas.transform, false);
        _capsule.anchorMin = _capsule.anchorMax = new Vector2(0.5f, 1f);
        _capsule.pivot = new Vector2(0.5f, 1f);
        _capsule.anchoredPosition = ButtonPos + new Vector2(0f, ButtonSize * 0.5f + CapsulePad);
        _capsule.sizeDelta = new Vector2(ButtonSize + CapsulePad * 2f, ButtonSize + CapsulePad * 2f);
        var capImg = capGo.GetComponent<Image>();
        capImg.sprite = CapsuleSprite();
        capImg.type = Image.Type.Sliced;
        capImg.color = new Color(0.04f, 0.04f, 0.07f, 0.88f);
        capImg.raycastTarget = false;
        _capsuleGroup = capGo.GetComponent<CanvasGroup>();
        _capsuleGroup.alpha = 0f;
        _capsuleGroup.blocksRaycasts = false;

        var go = new GameObject("HudMenuButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        _button = go.GetComponent<RectTransform>();
        _button.SetParent(canvas.transform, false);
        _button.anchorMin = _button.anchorMax = new Vector2(0.5f, 1f);
        _button.pivot = new Vector2(0.5f, 0.5f);
        _button.anchoredPosition = ButtonPos;
        _button.sizeDelta = new Vector2(ButtonSize, ButtonSize);
        _bg = go.GetComponent<Image>();
        _bg.sprite = PlayerBoardDisplay.GetCounterCircleSprite();
        _bg.color = new Color(0.06f, 0.06f, 0.1f, 0.92f);

        // Tres barras
        for (int i = 0; i < 3; i++)
        {
            var bar = NewRect("Bar" + i, _button, typeof(CanvasRenderer), typeof(Image));
            bar.anchorMin = bar.anchorMax = new Vector2(0.5f, 0.5f);
            bar.sizeDelta = new Vector2(40f, 6f);
            bar.anchoredPosition = new Vector2(0f, 13f - i * 13f);
            var img = bar.GetComponent<Image>();
            img.color = Color.white;
            img.raycastTarget = false;
        }
        // Punto rojo: hay una cadena en curso
        var dot = NewRect("Dot", _button, typeof(CanvasRenderer), typeof(Image));
        dot.anchorMin = dot.anchorMax = new Vector2(1f, 1f);
        dot.sizeDelta = new Vector2(22f, 22f);
        dot.anchoredPosition = new Vector2(-12f, -12f);
        _dot = dot.GetComponent<Image>();
        _dot.sprite = PlayerBoardDisplay.GetCounterCircleSprite();
        _dot.color = new Color(0.86f, 0.12f, 0.12f, 1f);
        _dot.raycastTarget = false;
        _dot.gameObject.SetActive(false);
        // Punto verde: un alma global sumó contadores y el jugador aún no abrió el menú de almas
        var gdot = NewRect("GreenDot", _button, typeof(CanvasRenderer), typeof(Image));
        gdot.anchorMin = gdot.anchorMax = new Vector2(0f, 1f);
        gdot.sizeDelta = new Vector2(22f, 22f);
        gdot.anchoredPosition = new Vector2(12f, -12f);
        _greenDot = gdot.GetComponent<Image>();
        _greenDot.sprite = PlayerBoardDisplay.GetCounterCircleSprite();
        _greenDot.color = new Color(0.25f, 0.9f, 0.3f, 1f);
        _greenDot.raycastTarget = false;
        _greenDot.gameObject.SetActive(false);

        // Lista desplegable debajo del botón
        var listGo = new GameObject("HudMenuList", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter), typeof(CanvasGroup));
        _list = listGo.GetComponent<RectTransform>();
        _list.SetParent(canvas.transform, false);
        _list.anchorMin = _list.anchorMax = new Vector2(0.5f, 1f);
        _list.pivot = new Vector2(0.5f, 1f);
        _list.anchoredPosition = ButtonPos + new Vector2(0f, -ButtonSize * 0.5f - 6f);
        _list.sizeDelta = new Vector2(ItemSize + 16f, 0f);
        var vlg = listGo.GetComponent<VerticalLayoutGroup>();
        vlg.childAlignment = TextAnchor.UpperCenter;
        vlg.childControlWidth = vlg.childControlHeight = false;
        vlg.childForceExpandWidth = vlg.childForceExpandHeight = false;
        vlg.spacing = 10f;
        vlg.padding = new RectOffset(8, 8, 8, 8);
        listGo.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        _listGroup = listGo.GetComponent<CanvasGroup>();
        _listGroup.alpha = 0f;
        _listGroup.blocksRaycasts = false;
        _listGroup.interactable = false;

        // Parte normal del HUD (sin canvas propio): queda DEBAJO de todos los paneles (cadena, almas, habitación, decisiones...).
        // Orden dentro del HUD: la cápsula al fondo, encima el botón y la lista con sus botones.
        _capsule.SetSiblingIndex(0);
        _button.SetSiblingIndex(1);
        _list.SetSiblingIndex(2);
    }

    private const float CapsulePad = 6f;

    /// <summary>Círculo con bordes para estirarlo (Sliced) en forma de cápsula.</summary>
    private static Sprite CapsuleSprite()
    {
        if (s_capsuleSprite != null) return s_capsuleSprite;
        const int n = 64;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        float r = n * 0.5f;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(r - d)));
            }
        tex.Apply();
        s_capsuleSprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(31, 31, 31, 31));
        return s_capsuleSprite;
    }

    private void Update()
    {
        if (_button == null) return;

        // Se ve recién cuando el tablero está listo (después de la presentación de las almas bonus)
        var gm = GameManager.Instance;
        bool show = gm != null && gm.BonusSoulsButtonReady;
        if (_button.gameObject.activeSelf != show)
        {
            _button.gameObject.SetActive(show);
            _list.gameObject.SetActive(show);
            _capsule.gameObject.SetActive(show);
        }
        if (!show) { _open = false; BonusSoulsUI.Instance?.SetHeld(false); return; }

        int available = 0;
        foreach (Transform c in _list) if (c.gameObject.activeSelf) available++;
        bool chain = (ChainUI.Instance != null && ChainUI.Instance.ToggleVisible) || (DeckRearrangeUI.Instance != null && DeckRearrangeUI.Instance.ToggleVisible);
        if (_dot.gameObject.activeSelf != chain) _dot.gameObject.SetActive(chain);
        bool fresh = !_open && BonusSoulsUI.Instance != null && BonusSoulsUI.Instance.HasUnseen; // con el menú abierto ya se ve el del botón de almas
        if (_greenDot.gameObject.activeSelf != fresh) _greenDot.gameObject.SetActive(fresh);
        _bg.color = new Color(0.06f, 0.06f, 0.1f, available > 0 ? 0.92f : 0.55f);

        // Hover sobre el botón o sobre la lista abierta: se despliega; al salir, se cierra con un pequeño margen
        Camera uiCam = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
        Vector2 mouse = Input.mousePosition;
        bool blocked = PauseMenuUI.IsOpen || PauseMenuUI.NoticeOpen;
        bool over = !blocked && (RectTransformUtility.RectangleContainsScreenPoint(_button, mouse, uiCam)
            || (_open && available > 0 && RectTransformUtility.RectangleContainsScreenPoint(_list, mouse, uiCam)));
        if (over) _lastHover = Time.unscaledTime;
        bool open = available > 0 && Time.unscaledTime - _lastHover < 0.3f;
        if (open != _open)
        {
            _open = open;
            _listGroup.DOKill();
            _listGroup.DOFade(open ? 1f : 0f, 0.15f).SetUpdate(true);
            _listGroup.blocksRaycasts = open;
            _listGroup.interactable = open;
            _list.DOKill();
            _list.anchoredPosition = ButtonPos + new Vector2(0f, -ButtonSize * 0.5f - (open ? 20f : 6f));
            _list.DOAnchorPosY(ButtonPos.y - ButtonSize * 0.5f - 6f, 0.15f).SetUpdate(true);
            // La cápsula se estira hacia abajo hasta cubrir los botones
            LayoutRebuilder.ForceRebuildLayoutImmediate(_list);
            float full = ButtonSize + CapsulePad * 2f + (open ? LayoutUtility.GetPreferredHeight(_list) - 2f : 0f);
            _capsule.DOKill();
            _capsuleGroup.DOKill();
            _capsule.DOSizeDelta(new Vector2(ButtonSize + CapsulePad * 2f, full), 0.18f).SetEase(Ease.OutCubic).SetUpdate(true);
            _capsuleGroup.DOFade(open ? 1f : 0f, 0.15f).SetUpdate(true);
        }

        // Atajos (no mientras se escribe en el chat o hay un menú encima)
        if (blocked || ChatUI.IsTyping)
        {
            if (KeyBindings.Down(KeyBindings.Action.BonusSouls)) Debug.Log($"[HudMenu][DIAG] Tecla de almas ignorada: pausa={PauseMenuUI.IsOpen}, aviso={PauseMenuUI.NoticeOpen}, escribiendoEnChat={ChatUI.IsTyping}");
            BonusSoulsUI.Instance?.SetHeld(false);
            return;
        }
        BonusSoulsUI.Instance?.SetHeld(KeyBindings.Held(KeyBindings.Action.BonusSouls));
        if (KeyBindings.Down(KeyBindings.Action.ChainToggle))
        {
            // La ventana de efecto abierta (reordenar el mazo...) tiene prioridad; si no hay, la cadena
            if (DeckRearrangeUI.Instance != null && DeckRearrangeUI.Instance.ToggleVisible) DeckRearrangeUI.Instance.ToggleMinimized();
            else ChainUI.Instance?.ToggleMinimized();
        }
    }

    private static RectTransform NewRect(string name, Transform parent, params System.Type[] components)
    {
        var types = new System.Type[components.Length + 1];
        types[0] = typeof(RectTransform);
        System.Array.Copy(components, 0, types, 1, components.Length);
        var go = new GameObject(name, types);
        var rt = go.GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        return rt;
    }
}
