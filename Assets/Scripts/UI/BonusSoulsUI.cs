using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Almas globales: botón redondo (debajo del de la cadena) con la cantidad de almas aún disponibles. Al pulsarlo se abre un panel con las
/// almas de la partida: las disponibles a color, las ganadas en gris con el nombre de quién la ganó. Clic en una carta = vista previa.
/// Se crea solo por código (GameManager llama a Ensure al empezar la partida).
/// </summary>
public class BonusSoulsUI : MonoBehaviour
{
    public static BonusSoulsUI Instance { get; private set; }

    private Canvas _canvas;
    private RectTransform _button, _panelRoot, _cardsRow, _box;
    private CanvasGroup _group;
    private TextMeshProUGUI _count;
    private Image _newDot;   // punto verde: subió el contador de un alma y el jugador todavía no abrió el menú
    private bool _unseen;
    private bool _open;
    /// <summary>¿Hay contadores nuevos en alguna alma que este jugador aún no miró? (punto verde también en la hamburguesa)</summary>
    public bool HasUnseen => _unseen && !_open;
    private bool _dirty = true;
    private static readonly Vector2 CornerPos = new Vector2(26f + 46f, -26f - 46f);
    private static readonly Vector2 BelowChainPos = new Vector2(26f + 46f, -130f - 46f);

    public static void Ensure()
    {
        if (Instance != null) return;
        new GameObject("BonusSoulsUI").AddComponent<BonusSoulsUI>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (GameManager.Instance != null) { GameManager.Instance.OnBonusSoulsChanged -= MarkDirty; GameManager.Instance.OnBonusSoulCounterChanged -= OnCounterChanged; }
    }

    private void OnCounterChanged(int index, int value)
    {
        if (_open) return; // lo está viendo: la fila se reconstruye sola
        _unseen = true;
        if (_newDot != null) { _newDot.transform.DOKill(true); _newDot.transform.DOPunchScale(Vector3.one * 0.5f, 0.4f, 6, 0.6f).SetUpdate(true); }
        PunchButton();
    }

    private void Start()
    {
        Build();
        if (GameManager.Instance != null) { GameManager.Instance.OnBonusSoulsChanged += MarkDirty; GameManager.Instance.OnBonusSoulCounterChanged += OnCounterChanged; }
    }

    private void MarkDirty() { _dirty = true; }

    private void Update()
    {
        if (_canvas == null) Build();
        if (_button == null) return;
        var gm = GameManager.Instance;
        bool want = gm != null && gm.BonusSoulCount > 0 && gm.BonusSoulsButtonReady;
        if (_button.gameObject.activeSelf != want) _button.gameObject.SetActive(want);
        if (!want && _open) SetOpen(false);
        if (_open && _panelRoot != null && !_panelRoot.gameObject.activeSelf) _open = false; // abierto "de nombre" pero sin panel: se corrige
        // En la esquina; si aparece el botón de la cadena (que usa la esquina), se corre debajo de él
        Vector2 pos = ChainUI.Instance != null && ChainUI.Instance.ToggleVisible ? BelowChainPos : CornerPos;
        if (!HudMenuUI.IsDocked(_button) && (_button.anchoredPosition - pos).sqrMagnitude > 0.5f) _button.anchoredPosition = Vector2.Lerp(_button.anchoredPosition, pos, Mathf.Clamp01(Time.unscaledDeltaTime * 14f));
        if (_newDot != null && _newDot.gameObject.activeSelf != HasUnseen) _newDot.gameObject.SetActive(HasUnseen);
        if (_dirty && gm != null)
        {
            _dirty = false;
            _count.text = gm.BonusSoulsAvailable.ToString();
            if (_open) RebuildCards();
        }
    }

    /// <summary>Posición del botón en el mundo (para que las cartas de la presentación vuelen hacia él).</summary>
    public bool TryGetButtonWorldPosition(Camera cam, out Vector3 world)
    {
        world = Vector3.zero;
        if (_button == null || cam == null || _canvas == null) return false;
        Canvas.ForceUpdateCanvases();
        Camera uiCam = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
        var target = HudMenuUI.VisibleAnchorFor(_button); // con el menú cerrado, hacia la hamburguesa
        Vector2 screen = RectTransformUtility.WorldToScreenPoint(uiCam, target.TransformPoint(target.rect.center));
        world = cam.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 10f));
        world.z = 0f;
        return true;
    }

    public void PunchButton()
    {
        if (_button == null) return;
        if (HudMenuUI.VisibleAnchorFor(_button) != _button) { HudMenuUI.Punch(); return; }
        _button.DOKill(true);
        _button.DOPunchScale(Vector3.one * 0.35f, 0.45f, 7, 0.6f);
    }

    // ---------------- Construcción ----------------

    private void Build()
    {
        if (_canvas != null) return;
        Canvas canvas = null;
        if (CardPreviewUI.Instance != null && CardPreviewUI.Instance.previewContainer != null)
            canvas = CardPreviewUI.Instance.previewContainer.GetComponentInParent<Canvas>(true);
        if (canvas == null) canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null) return;
        _canvas = canvas.rootCanvas;

        // Botón (debajo del botón de la cadena, que está en la esquina superior izquierda)
        var go = new GameObject("BonusSoulsToggle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        _button = go.GetComponent<RectTransform>();
        _button.SetParent(_canvas.transform, false);
        _button.anchorMin = _button.anchorMax = new Vector2(0f, 1f);
        _button.pivot = new Vector2(0.5f, 0.5f);
        _button.anchoredPosition = CornerPos;
        _button.sizeDelta = new Vector2(92f, 92f);
        var bg = go.GetComponent<Image>();
        bg.sprite = PlayerBoardDisplay.GetCounterCircleSprite();
        bg.color = new Color(0.06f, 0.06f, 0.1f, 0.92f);
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = bg;
        btn.onClick.AddListener(() => SetOpen(!_open));

        var icon = NewRect("Icon", _button, typeof(CanvasRenderer), typeof(Image));
        icon.anchorMin = icon.anchorMax = new Vector2(0.5f, 0.5f);
        icon.sizeDelta = new Vector2(64f, 64f);
        var iconImg = icon.GetComponent<Image>();
        iconImg.sprite = FindSoulIcon();
        iconImg.preserveAspect = true;
        iconImg.raycastTarget = false;

        var badge = NewRect("Badge", _button, typeof(CanvasRenderer), typeof(Image));
        badge.anchorMin = badge.anchorMax = new Vector2(1f, 0f);
        badge.anchoredPosition = new Vector2(-10f, 12f);
        badge.sizeDelta = new Vector2(40f, 40f);
        var bImg = badge.GetComponent<Image>();
        bImg.sprite = PlayerBoardDisplay.GetCounterCircleSprite();
        bImg.color = new Color(0.35f, 0.55f, 0.9f, 1f);
        bImg.raycastTarget = false;
        _count = NewText(badge, "Count", 26f, Color.white);
        Stretch(_count.rectTransform);

        // Punto verde (arriba a la derecha): hay contadores nuevos sin mirar
        var nd = NewRect("NewDot", _button, typeof(CanvasRenderer), typeof(Image));
        nd.anchorMin = nd.anchorMax = new Vector2(1f, 1f);
        nd.anchoredPosition = new Vector2(-12f, -12f);
        nd.sizeDelta = new Vector2(24f, 24f);
        _newDot = nd.GetComponent<Image>();
        _newDot.sprite = PlayerBoardDisplay.GetCounterCircleSprite();
        _newDot.color = new Color(0.25f, 0.9f, 0.3f, 1f);
        _newDot.raycastTarget = false;
        _newDot.gameObject.SetActive(false);

        // Panel: fondo oscuro de pantalla completa (clic = cerrar) + caja centrada con las almas
        var rootGO = new GameObject("BonusSoulsPanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        _panelRoot = rootGO.GetComponent<RectTransform>();
        _panelRoot.SetParent(_canvas.transform, false);
        Stretch(_panelRoot);
        var dim = rootGO.GetComponent<Image>();
        dim.color = new Color(0f, 0f, 0f, 0.6f);
        rootGO.GetComponent<Button>().transition = Selectable.Transition.None;
        rootGO.GetComponent<Button>().onClick.AddListener(() => SetOpen(false));

        _group = rootGO.AddComponent<CanvasGroup>();
        var box = NewRect("Box", _panelRoot, typeof(CanvasRenderer), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        box.anchorMin = box.anchorMax = new Vector2(0.5f, 0.5f);
        box.pivot = new Vector2(0.5f, 0.5f);
        box.GetComponent<Image>().color = new Color(0.03f, 0.03f, 0.05f, 0.96f);
        _box = box;
        var v = box.GetComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(36, 36, 18, 26);
        v.spacing = 14f;
        v.childAlignment = TextAnchor.UpperCenter;
        v.childControlWidth = v.childControlHeight = true;
        v.childForceExpandWidth = v.childForceExpandHeight = false;
        var fit = box.GetComponent<ContentSizeFitter>();
        fit.horizontalFit = fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var title = NewText(box, "Title", 38f, Color.white);
        title.text = "Almas globales";
        title.gameObject.AddComponent<LayoutElement>().preferredHeight = 50f;

        var row = NewRect("Cards", box, typeof(HorizontalLayoutGroup));
        _cardsRow = row;
        var h = row.GetComponent<HorizontalLayoutGroup>();
        h.spacing = 28f;
        h.childAlignment = TextAnchor.MiddleCenter;
        h.childControlWidth = h.childControlHeight = true;
        h.childForceExpandWidth = h.childForceExpandHeight = false;

        PanelMinimizeUtil.RegisterBlocker(_panelRoot, () => _open);
        Canvas.ForceUpdateCanvases();
        _panelRoot.gameObject.SetActive(false);
        _button.gameObject.SetActive(false);
        HudMenuUI.Dock(_button, 1, _canvas); // dentro del menú desplegable junto al temporizador
    }

    private bool _heldOpen;

    /// <summary>Mantener Tab: el panel se muestra mientras la tecla esté apretada (si no estaba abierto ya).</summary>
    public void SetHeld(bool held)
    {
        if (held && !_heldOpen)
        {
            // Estado trabado: figuraba abierto pero el panel ya no se ve (se cerró por otro lado, p.ej. al recargar la partida)
            if (_open && (_panelRoot == null || !_panelRoot.gameObject.activeSelf)) _open = false;
            if (_button == null || !_button.gameObject.activeSelf)
            {
                if (KeyBindings.Down(KeyBindings.Action.BonusSouls)) Debug.Log("[BonusSouls][DIAG] Tecla de almas ignorada: el botón de las almas no está activo");
                return;
            }
            _heldOpen = true;
            if (!_open) SetOpen(true); // ya abierto con clic: Tab lo toma y al soltarlo se cierra
        }
        else if (!held && _heldOpen)
        {
            _heldOpen = false;
            SetOpen(false);
        }
    }

    /// <summary>Abre/cierra el panel con animación: el fondo se funde y la caja crece desde el botón (y vuelve a él al cerrarse).</summary>
    private void SetOpen(bool open)
    {
        if (_open == open && (_panelRoot == null || _panelRoot.gameObject.activeSelf == open)) return;
        _open = open;
        if (_panelRoot == null) return;
        _group.DOKill();
        _box.DOKill();
        if (open)
        {
            _unseen = false; // entró al menú: ya vio los contadores
            _panelRoot.gameObject.SetActive(true);
            _panelRoot.SetAsLastSibling();
            if (!HudMenuUI.IsDocked(_button)) _button.SetAsLastSibling();
            RebuildCards();
            _group.alpha = 0f;
            _group.blocksRaycasts = true;
            _box.localScale = Vector3.one * 0.6f;
            _box.anchoredPosition = BoxStartOffset();
            _group.DOFade(1f, 0.22f).SetUpdate(true);
            _box.DOScale(1f, 0.32f).SetEase(Ease.OutBack).SetUpdate(true);
            _box.DOAnchorPos(Vector2.zero, 0.28f).SetEase(Ease.OutCubic).SetUpdate(true);
            // las cartas entran de una en una
            for (int i = 0; i < _cardsRow.childCount; i++)
            {
                var c = _cardsRow.GetChild(i);
                c.localScale = Vector3.one * 0.7f;
                c.DOScale(1f, 0.3f).SetEase(Ease.OutBack).SetDelay(0.08f + i * 0.07f).SetUpdate(true);
            }
            if (CardPreviewUI.Instance != null) CardPreviewUI.Instance.EnsureAbove(_panelRoot);
        }
        else
        {
            _group.blocksRaycasts = false;
            _group.DOFade(0f, 0.2f).SetUpdate(true);
            _box.DOScale(0.6f, 0.22f).SetEase(Ease.InBack).SetUpdate(true);
            _box.DOAnchorPos(BoxStartOffset(), 0.22f).SetEase(Ease.InCubic).SetUpdate(true)
                .OnComplete(() => { if (!_open && _panelRoot != null) _panelRoot.gameObject.SetActive(false); });
        }
    }

    /// <summary>Desde dónde sale la caja: la posición del botón, relativa al centro del panel.</summary>
    private Vector2 BoxStartOffset()
    {
        if (_button == null || _panelRoot == null) return Vector2.zero;
        Vector3 local = _panelRoot.InverseTransformPoint(HudMenuUI.VisibleAnchorFor(_button).position);
        return new Vector2(local.x, local.y) * 0.85f;
    }

    private void RebuildCards()
    {
        var gm = GameManager.Instance;
        if (gm == null || _cardsRow == null) return;
        for (int i = _cardsRow.childCount - 1; i >= 0; i--) Destroy(_cardsRow.GetChild(i).gameObject);
        for (int i = 0; i < gm.BonusSoulCount; i++)
        {
            var card = gm.GetBonusSoul(i);
            var winner = gm.GetBonusSoulWinner(i);
            var col = NewRect("Soul" + i, _cardsRow, typeof(VerticalLayoutGroup));
            var cv = col.GetComponent<VerticalLayoutGroup>();
            cv.spacing = 8f;
            cv.childAlignment = TextAnchor.UpperCenter;
            cv.childControlWidth = cv.childControlHeight = true;
            cv.childForceExpandWidth = cv.childForceExpandHeight = false;

            var imgRt = NewRect("Card", col, typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
            var le = imgRt.GetComponent<LayoutElement>();
            le.preferredWidth = 290f; le.preferredHeight = 405f;
            var img = imgRt.GetComponent<Image>();
            Sprite front = card.frontSprite;
            if (front == null && !string.IsNullOrEmpty(card.frontSpritePath)) front = Resources.Load<Sprite>(card.frontSpritePath);
            img.sprite = front;
            img.preserveAspect = true;
            img.color = winner != null ? new Color(0.42f, 0.42f, 0.42f, 1f) : Color.white;
            bool won = winner != null;
            imgRt.GetComponent<Button>().onClick.AddListener(() =>
            {
                if (CardPreviewUI.Instance != null) { CardPreviewUI.Instance.ShowCardData(card, won); CardPreviewUI.Instance.EnsureAbove(_panelRoot); }
            });

            if (GameManager.BonusSoulUsesCounters(card)) AddCounterPips(col, card, won);

            var label = NewText(col, "State", 26f, won ? new Color(1f, 0.8f, 0.35f) : new Color(0.6f, 0.9f, 1f));
            label.text = won ? $"Ganada por {winner.playerName}" : "Disponible";
            label.gameObject.AddComponent<LayoutElement>().preferredHeight = 34f;
        }
    }

    /// <summary>Fila de contadores debajo de la carta (Soul of Pride / Lust / Wrath): un círculo por contador necesario, llenos los puestos.</summary>
    private static void AddCounterPips(Transform col, CardData card, bool won)
    {
        int max = Mathf.Max(1, card.bonusSoulThreshold);
        int have = Mathf.Clamp(card.counters, 0, max);
        var row = NewRect("Counters", col, typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        row.GetComponent<LayoutElement>().preferredHeight = 34f;
        var h = row.GetComponent<HorizontalLayoutGroup>();
        h.spacing = 8f;
        h.childAlignment = TextAnchor.MiddleCenter;
        h.childControlWidth = h.childControlHeight = true;
        h.childForceExpandWidth = h.childForceExpandHeight = false;
        var circle = PlayerBoardDisplay.GetCounterCircleSprite();
        for (int k = 0; k < max; k++)
        {
            var pip = NewRect("Pip" + k, row, typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
            var ple = pip.GetComponent<LayoutElement>();
            ple.preferredWidth = ple.preferredHeight = 26f;
            var img = pip.GetComponent<Image>();
            img.sprite = circle;
            img.raycastTarget = false;
            bool on = k < have;
            img.color = on ? (won ? new Color(0.55f, 0.55f, 0.55f, 1f) : new Color(0.25f, 0.9f, 0.3f, 1f)) : new Color(1f, 1f, 1f, 0.18f);
        }
        var txt = NewText(row, "Count", 24f, Color.white);
        txt.text = $"{have}/{max}";
        var tle = txt.gameObject.AddComponent<LayoutElement>();
        tle.preferredWidth = 56f; tle.preferredHeight = 30f;
    }

    private static Sprite FindSoulIcon()
    {
        foreach (var b in FindObjectsByType<PlayerBoardDisplay>(FindObjectsSortMode.None))
            if (b != null && b.soulsIconRenderer != null && b.soulsIconRenderer.sprite != null) return b.soulsIconRenderer.sprite;
        return Resources.Load<Sprite>("Cards/Back/Bonus_Soul_Back");
    }

    // ---------------- Helpers ----------------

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

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    private static TextMeshProUGUI NewText(Transform parent, string name, float size, Color color)
    {
        var rt = NewRect(name, parent);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        t.alignment = TextAlignmentOptions.Center;
        t.fontSize = size;
        t.color = color;
        t.raycastTarget = false;
        t.richText = true;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        var outline = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (outline != null) t.fontSharedMaterial = outline;
        return t;
    }
}
