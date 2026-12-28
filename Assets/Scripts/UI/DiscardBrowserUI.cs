using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Visor de una pila de descarte: una lista vertical con scroll (y barra) pegada al borde izquierdo con TODAS las
/// cartas de la pila en miniatura, la más reciente arriba. Al hacer clic en una se muestra su preview en gris
/// (CardPreviewUI.ShowCardData con grayscale). Se abre al hacer clic en una pila de descarte (DiscardPileUI) y se
/// cierra con la X o volviendo a hacer clic en la misma pila. Se refresca solo si la pila cambia mientras está
/// abierto. Lee las pilas de GameManager (que también existen en los clientes), así que sirve igual en red.
/// Runtime sin prefab; se adjunta al GameManager.
/// </summary>
public class DiscardBrowserUI : MonoBehaviour
{
    public static DiscardBrowserUI Instance { get; private set; }

    private const float PanelWidth = 210f;
    private const float ThumbW = 164f;
    private const float ThumbH = 230f;

    private RectTransform _root;
    private TextMeshProUGUI _title;
    private RectTransform _content;
    private ScrollRect _scroll;
    private CardType _pile;
    private bool _open;
    private int _openedFrame = -1;
    private int _lastCount = -1;
    private CardData _lastTop;
    private CardData _selected;
    private bool _cursesMode;          // con _soulsPlayer: lista las MALDICIONES de ese jugador en vez de sus almas
    private List<CardData> PlayerList() => _cursesMode ? CurseList(_soulsPlayer) : SoulList(_soulsPlayer);

    // The Lost: su propia carta de personaje cuenta como alma (empieza con 1). Se muestra en la lista de almas.
    private static readonly Dictionary<int, CardData> s_characterSoulCards = new Dictionary<int, CardData>();
    private static List<CardData> SoulList(PlayerData p)
    {
        var list = new List<CardData>();
        if (p == null) return list;
        var gm = GameManager.Instance;
        var so = gm != null ? gm.GetCharacterSO(p.character) : null;
        if (so != null && so.startingSouls > 0 && p.souls > p.soulCards.Count)
        {
            if (!s_characterSoulCards.TryGetValue(p.playerId, out var cc) || cc == null || cc.cardName != so.characterName)
            {
                cc = new CardData(-1, so.characterName, CardType.Character, null) { frontSprite = so.characterCardFront };
                s_characterSoulCards[p.playerId] = cc;
            }
            int n = Mathf.Min(so.startingSouls, p.souls - p.soulCards.Count);
            for (int i = 0; i < n; i++) list.Add(cc); // primero (abajo): fue su primera alma
        }
        list.AddRange(p.soulCards);
        return list;
    }
    private static List<CardData> CurseList(PlayerData p)
    {
        var list = new List<CardData>();
        if (p == null) return list;
        if (p.passiveItems != null) foreach (var c in p.passiveItems) if (GameManager.IsCurse(c)) list.Add(c);
        if (p.activeItems != null) foreach (var c in p.activeItems) if (GameManager.IsCurse(c)) list.Add(c);
        return list;
    }
    private PlayerData _soulsPlayer;   // != null = modo "almas de un jugador" (cartas que le dieron cada alma)
    private float _closedAt = -10f;

    public bool IsOpen => _open;
    public CardType OpenPile => _pile;

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        if (!_open || GameManager.Instance == null) return;
        if (_soulsPlayer != null)
        {
            if (PlayerList().Count != _lastCount) Rebuild();
            if (ChatUI.EscPressed()) Close();
            if (Input.GetMouseButtonDown(0) && Time.frameCount != _openedFrame && !PointerOverPanel()) Close();
            return;
        }
        // Si la pila cambia mientras está abierta (se descarta o se rebaraja), se reconstruye la lista
        int count = GameManager.Instance.GetDiscardCount(_pile);
        var top = GameManager.Instance.GetTopDiscard(_pile);
        if (count != _lastCount || top != _lastTop) Rebuild();
        if (ChatUI.EscPressed()) Close();
        // Clic en cualquier lugar fuera del panel lateral lo cierra (no el mismo frame en que se abrió)
        if (Input.GetMouseButtonDown(0) && Time.frameCount != _openedFrame && !PointerOverPanel()) Close();
    }

    private bool PointerOverPanel()
    {
        var canvas = _root.GetComponentInParent<Canvas>();
        var root = canvas != null ? canvas.rootCanvas : null;
        Camera cam = (root != null && root.renderMode != RenderMode.ScreenSpaceOverlay) ? root.worldCamera : null;
        return RectTransformUtility.RectangleContainsScreenPoint(_root, Input.mousePosition, cam);
    }

    // ---------------------------------------------------------------- API

    /// <summary>Abre el visor de esa pila; si ya estaba abierto para la misma pila, lo cierra.</summary>
    public void Toggle(CardType pile)
    {
        if (_open && _pile == pile) { Close(); return; }
        Open(pile);
    }

    /// <summary>Lista vertical de las cartas que dieron cada alma a 'player' (monstruos, Lost Soul, The Bone...). Con 0 almas no abre nada.</summary>
    public void ToggleSouls(PlayerData player) => TogglePlayerList(player, false);

    /// <summary>Lista vertical de las maldiciones de 'player' (clic en la calavera morada de su tablero).</summary>
    public void ToggleCurses(PlayerData player) => TogglePlayerList(player, true);

    private void TogglePlayerList(PlayerData player, bool curses)
    {
        if (player == null) return;
        if (_open && _soulsPlayer == player && _cursesMode == curses) { Close(); return; }
        // el clic fuera ya cerró el visor al pulsar; el botón dispara al soltar: no reabrir en ese mismo clic
        if (_soulsPlayer == player && _cursesMode == curses && Time.unscaledTime - _closedAt < 0.4f) return;
        var list = curses ? CurseList(player) : SoulList(player);
        if (list == null || list.Count == 0) { if (_open) Close(); return; }
        if (GameManager.Instance == null || !EnsureUI()) return;
        _cursesMode = curses;
        _soulsPlayer = player;
        _selected = null;
        _open = true;
        _lastCount = -1;
        _openedFrame = Time.frameCount;
        _root.gameObject.SetActive(true);
        _root.SetAsLastSibling();
        Rebuild();
        if (_scroll != null) _scroll.verticalNormalizedPosition = 1f;
    }

    public void Open(CardType pile)
    {
        if (GameManager.Instance == null || !EnsureUI()) return;
        _soulsPlayer = null;
        _pile = pile;
        _selected = null;
        _open = true;
        _openedFrame = Time.frameCount;
        _root.gameObject.SetActive(true);
        _root.SetAsLastSibling();
        Rebuild();
        if (_scroll != null) _scroll.verticalNormalizedPosition = 1f; // arriba = la carta más reciente
    }

    public void Close()
    {
        _closedAt = Time.unscaledTime;
        _open = false;
        if (_root != null) _root.gameObject.SetActive(false);
        if (CardPreviewUI.Instance != null && _selected != null) CardPreviewUI.Instance.HidePreview();
        _selected = null;
    }

    // ---------------------------------------------------------------- Contenido

    private static string PileName(CardType t)
    {
        switch (t)
        {
            case CardType.Loot: return "Loot";
            case CardType.Treasure: return "Tesoros";
            default: return "Monstruos";
        }
    }

    private void Rebuild()
    {
        var gm = GameManager.Instance;
        if (_soulsPlayer != null)
        {
            var souls = PlayerList();
            _lastCount = souls.Count;
            _title.text = _cursesMode
                ? $"Maldiciones de {_soulsPlayer.playerName}\n<size=70%>{souls.Count} {(souls.Count == 1 ? "maldición" : "maldiciones")}</size>"
                : $"Almas de {_soulsPlayer.playerName}\n<size=70%>{souls.Count} {(souls.Count == 1 ? "alma" : "almas")}</size>";
            for (int i = _content.childCount - 1; i >= 0; i--) Destroy(_content.GetChild(i).gameObject);
            if (souls.Count == 0) { Close(); return; }
            for (int i = souls.Count - 1; i >= 0; i--) AddThumb(souls[i]); // la más reciente arriba
            return;
        }
        var cards = gm.GetDiscardCards(_pile);
        _lastCount = cards.Count;
        _lastTop = cards.Count > 0 ? cards[cards.Count - 1] : null;
        _title.text = $"{PileName(_pile)}\n<size=70%>{cards.Count} cartas</size>";

        for (int i = _content.childCount - 1; i >= 0; i--) Destroy(_content.GetChild(i).gameObject);

        if (cards.Count == 0)
        {
            Close();
            return;
        }

        // La más reciente (la de arriba de la pila) primero
        for (int i = cards.Count - 1; i >= 0; i--) AddThumb(cards[i]);
    }

    private void AddThumb(CardData card)
    {
        var go = new GameObject("Thumb", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
        go.transform.SetParent(_content, false);
        var img = go.GetComponent<Image>();
        Sprite sp = card != null ? card.frontSprite : null;
        if (sp == null && card != null && !string.IsNullOrEmpty(card.frontSpritePath)) sp = Resources.Load<Sprite>(card.frontSpritePath);
        img.sprite = sp;
        img.preserveAspect = true;
        img.color = sp != null ? Color.white : new Color(0.2f, 0.2f, 0.25f, 1f);
        var le = go.GetComponent<LayoutElement>();
        le.preferredWidth = ThumbW;
        le.preferredHeight = ThumbH;

        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        var colors = btn.colors;
        colors.highlightedColor = new Color(1f, 1f, 0.8f, 1f);
        colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
        btn.colors = colors;
        var captured = card;
        btn.onClick.AddListener(() => OnThumbClicked(captured));

        if (sp == null)
        {
            var tgo = new GameObject("Name", typeof(RectTransform));
            tgo.transform.SetParent(go.transform, false);
            var rt = tgo.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(4f, 4f); rt.offsetMax = new Vector2(-4f, -4f);
            var t = tgo.AddComponent<TextMeshProUGUI>();
            t.text = card != null ? card.cardName : "";
            t.alignment = TextAlignmentOptions.Center;
            t.fontSize = 16f;
            t.color = Color.white;
            t.raycastTarget = false;
            t.textWrappingMode = TextWrappingModes.Normal;
        }
    }

    private void OnThumbClicked(CardData card)
    {
        if (card == null || CardPreviewUI.Instance == null) return;
        _selected = card;
        CardPreviewUI.Instance.ShowCardData(card, grayscale: _soulsPlayer == null);
    }

    // ---------------------------------------------------------------- UI runtime

    private bool EnsureUI()
    {
        if (_root != null) return true;

        Canvas canvas = null;
        if (CardPreviewUI.Instance != null && CardPreviewUI.Instance.previewContainer != null)
            canvas = CardPreviewUI.Instance.previewContainer.GetComponentInParent<Canvas>(true);
        if (canvas == null) canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null) return false;
        canvas = canvas.rootCanvas;

        // Panel pegado al borde izquierdo, ocupa buena parte del alto
        var rootGO = new GameObject("DiscardBrowser", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        _root = rootGO.GetComponent<RectTransform>();
        _root.SetParent(canvas.transform, false);
        AboveHandCanvas.Apply(rootGO, 80); // por encima de la mano: las cartas no tapan sus botones
        _root.anchorMin = new Vector2(0f, 0.1f);
        _root.anchorMax = new Vector2(0f, 0.9f);
        _root.pivot = new Vector2(0f, 0.5f);
        _root.anchoredPosition = Vector2.zero;
        _root.sizeDelta = new Vector2(PanelWidth, 0f);
        rootGO.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.78f);

        // Título (arriba)
        var titleGO = new GameObject("Title", typeof(RectTransform));
        titleGO.transform.SetParent(_root, false);
        var trt = titleGO.GetComponent<RectTransform>();
        trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = new Vector2(1f, 1f);
        trt.pivot = new Vector2(0.5f, 1f);
        trt.anchoredPosition = new Vector2(0f, -6f);
        trt.sizeDelta = new Vector2(-12f, 56f);
        _title = titleGO.AddComponent<TextMeshProUGUI>();
        _title.alignment = TextAlignmentOptions.Center;
        _title.fontSize = 26f;
        _title.enableAutoSizing = true; _title.fontSizeMin = 12f; _title.fontSizeMax = 26f; // títulos largos ("Almas de ...") se encogen para caber
        _title.color = Color.white;
        _title.raycastTarget = false;
        _title.richText = true;
        _title.textWrappingMode = TextWrappingModes.NoWrap;
        var outline = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (outline != null) _title.fontSharedMaterial = outline;

        // Zona con scroll vertical (debajo del título) + barra a la derecha
        var viewGO = new GameObject("Scroll", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(ScrollRect));
        viewGO.transform.SetParent(_root, false);
        var vrt = viewGO.GetComponent<RectTransform>();
        vrt.anchorMin = Vector2.zero; vrt.anchorMax = Vector2.one;
        vrt.offsetMin = new Vector2(4f, 6f);
        vrt.offsetMax = new Vector2(-4f, -66f);
        var vimg = viewGO.GetComponent<Image>();
        vimg.color = new Color(1f, 1f, 1f, 0.04f);
        _scroll = viewGO.GetComponent<ScrollRect>();

        var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        viewport.transform.SetParent(viewGO.transform, false);
        var vprt = viewport.GetComponent<RectTransform>();
        vprt.anchorMin = Vector2.zero; vprt.anchorMax = Vector2.one;
        vprt.offsetMin = Vector2.zero; vprt.offsetMax = new Vector2(-14f, 0f); // deja sitio a la barra

        var contentGO = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        contentGO.transform.SetParent(viewport.transform, false);
        _content = contentGO.GetComponent<RectTransform>();
        _content.anchorMin = new Vector2(0f, 1f); _content.anchorMax = new Vector2(1f, 1f);
        _content.pivot = new Vector2(0.5f, 1f);
        _content.anchoredPosition = Vector2.zero;
        _content.sizeDelta = Vector2.zero;
        var vlg = contentGO.GetComponent<VerticalLayoutGroup>();
        vlg.spacing = 8f;
        vlg.padding = new RectOffset(4, 4, 4, 8);
        vlg.childAlignment = TextAnchor.UpperCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = false;
        vlg.childForceExpandHeight = false;
        contentGO.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Barra vertical (el "slider")
        var barGO = new GameObject("Scrollbar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Scrollbar));
        barGO.transform.SetParent(viewGO.transform, false);
        var brt = barGO.GetComponent<RectTransform>();
        brt.anchorMin = new Vector2(1f, 0f); brt.anchorMax = new Vector2(1f, 1f);
        brt.pivot = new Vector2(1f, 0.5f);
        brt.sizeDelta = new Vector2(12f, 0f);
        brt.anchoredPosition = Vector2.zero;
        barGO.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.12f);
        var slidingArea = new GameObject("Sliding Area", typeof(RectTransform));
        slidingArea.transform.SetParent(barGO.transform, false);
        var sart = slidingArea.GetComponent<RectTransform>();
        sart.anchorMin = Vector2.zero; sart.anchorMax = Vector2.one; sart.offsetMin = sart.offsetMax = Vector2.zero;
        var handle = new GameObject("Handle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        handle.transform.SetParent(slidingArea.transform, false);
        var hrt = handle.GetComponent<RectTransform>();
        hrt.anchorMin = Vector2.zero; hrt.anchorMax = Vector2.one; hrt.offsetMin = hrt.offsetMax = Vector2.zero;
        var himg = handle.GetComponent<Image>();
        himg.color = new Color(0.9f, 0.9f, 0.95f, 0.85f);
        var bar = barGO.GetComponent<Scrollbar>();
        bar.direction = Scrollbar.Direction.BottomToTop;
        bar.handleRect = hrt;
        bar.targetGraphic = himg;

        _scroll.viewport = vprt;
        _scroll.content = _content;
        _scroll.horizontal = false;
        _scroll.vertical = true;
        _scroll.movementType = ScrollRect.MovementType.Clamped;
        _scroll.scrollSensitivity = 30f;
        _scroll.verticalScrollbar = bar;
        _scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

        _root.gameObject.SetActive(false);
        return true;
    }
}
