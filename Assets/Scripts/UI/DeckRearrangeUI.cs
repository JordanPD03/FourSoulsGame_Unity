using System.Collections.Generic;
using UnityEngine.EventSystems;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Interfaz (runtime, sin prefab) de Sleight of Hand para el jugador que la usa: muestra las cartas de la cima del
/// mazo elegido y hace clic en ellas EN EL ORDEN en que quiere dejarlas (la 1.ª queda arriba del mazo). Solo habla
/// con GameManager (RequestSubmitDeckOrder), así que funciona igual para el host y para un invitado. Se adjunta al GameManager.
/// </summary>
public class DeckRearrangeUI : MonoBehaviour
{
    public static DeckRearrangeUI Instance { get; private set; }

    private RectTransform _root;
    public bool IsOpen => _root != null && _root.gameObject.activeSelf;
    private TextMeshProUGUI _title;
    private TextMeshProUGUI _hint;
    private RectTransform _content;
    private RectTransform _buttonsRow;
    private readonly List<GameObject> _dynamic = new List<GameObject>();

    // Estado del paso "ordenar"
    private List<CardData> _cards;
    private readonly List<int> _picked = new List<int>();          // índices en el orden de clic (cima primero)
    private readonly List<TextMeshProUGUI> _badges = new List<TextMeshProUGUI>();
    private Button _confirmButton;
    private bool _submitted;
    private int _mode;       // 0 normal; 1 Ouija Board (solo Eventos); 2 More Options (solo mirar)
    private bool _ouijaHasEvent;
    private bool _pickOne;   // El Emperador / El Ermitaño: elegir UNA carta (cima); el resto va al fondo

    // Minimizar: clic en un espacio vacío fuera del panel lo oculta; el botón (arriba a la izquierda, con la carta en miniatura) lo reabre
    private bool _minimized;
    private bool _previewWasOpen;
    private CanvasGroup _rootGroup;
    private RectTransform _toggleRoot;
    private Image _toggleIcon;
    private readonly List<Outline> _slotBorders = new List<Outline>();

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---------------------------------------------------------------- API

    /// <summary>Paso 2: ordenar las cartas de la cima (cima -> fondo en el orden original).</summary>
    /// <summary>Nombre de la carta que origina la próxima ordenación (Sleight of Hand, Blessing of the Inner Eye...): lo fija el aviso de mirar el mazo.</summary>
    public static string NextSourceName;

    public void ShowOrder(DeckType deck, List<CardData> cards, bool pickOne = false)
    {
        _pickOne = pickOne;
        if (!EnsureUI() || cards == null) return;
        ClearDynamic();
        _submitted = false;
        _cards = cards;
        _picked.Clear();
        _badges.Clear();

        string deckName = deck == DeckType.Loot ? "Loot" : deck == DeckType.Treasure ? "Tesoros" : deck == DeckType.Room ? "Habitaciones" : "Monstruos";
        _title.text = pickOne ? $"Mazo de {deckName}: elige la carta de la cima" : $"{(string.IsNullOrEmpty(NextSourceName) ? "Sleight of Hand" : NextSourceName)}: mazo de {deckName}";
        _hint.text = pickOne ? "Elige 1 carta: queda arriba del mazo y las demás van al fondo" : "Haz clic en las cartas en el orden que quieres";
        _mode = NextSourceName == "Ouija Board" && pickOne ? 1 : NextSourceName == "More Options" && !pickOne ? 2 : 0;
        _ouijaHasEvent = false;
        if (_mode == 1) foreach (var c in cards) if (c != null && c.monsterKind == MonsterKind.Event) _ouijaHasEvent = true;
        if (_mode == 1)
        {
            _title.text = "Ouija Board: mazo de Monstruos";
            _hint.text = _ouijaHasEvent ? "Elige un Evento para ponerlo en un espacio de monstruos. El resto va al fondo al azar"
                                        : "No se reveló ningún Evento: todas van al fondo del mazo al azar";
        }
        else if (_mode == 2)
        {
            _title.text = "More Options: mazo de Tesoros";
            _hint.text = "Estas son las 2 cartas de la cima del mazo de Tesoros";
        }
        if (NextSourceName == "Black Candle" && !pickOne)
        {
            bool anyCurse = false;
            foreach (var c in cards) if (c != null && c.monsterKind == MonsterKind.Curse) anyCurse = true;
            _title.text = "Black Candle: mazo de Monstruos";
            if (anyCurse)
            {
                _mode = 2; // solo mirar: luego se reparten las maldiciones
                _hint.text = "Cartas reveladas: a continuación das las maldiciones";
            }
            else _hint.text = "Haz clic en el orden en que irán al fondo del mazo: la 1 queda más arriba";
        }

        for (int i = 0; i < cards.Count; i++) AddCardSlot(i, cards[i]);

        if (_mode == 2 || (_mode == 1 && !_ouijaHasEvent))
        {
            // Solo mirar (More Options) / Ouija sin Eventos: un único botón OK
            _confirmButton = AddButton("OK", new Color(0.2f, 0.65f, 0.25f, 1f), Submit);
            RefreshOrder();
            OpenPanel(deck); // antes este camino volvía sin mostrar el panel (More Options / Ouija sin Eventos / Black Candle con maldiciones)
            return;
        }
        AddButton("Reiniciar", new Color(0.55f, 0.55f, 0.6f, 1f), () => { _picked.Clear(); RefreshOrder(); });
        if (!pickOne) AddButton("Mantener orden", new Color(0.8f, 0.55f, 0.15f, 1f), () =>
        {
            _picked.Clear();
            for (int i = 0; i < _cards.Count; i++) _picked.Add(i);
            RefreshOrder(); // solo numera las cartas en su orden actual; hay que pulsar "Confirmar" para aplicar
        });
        _confirmButton = AddButton("Confirmar", new Color(0.2f, 0.65f, 0.25f, 1f), Submit);
        RefreshOrder();
        OpenPanel(deck);
    }

    private void OpenPanel(DeckType deck)
    {
        _minimized = false;
        if (_toggleIcon != null) _toggleIcon.sprite = FindSleightSprite() ?? Resources.Load<Sprite>(deck == DeckType.Loot ? "Cards/Back/Loot_Back" : deck == DeckType.Treasure ? "Cards/Back/Treasure_Back" : deck == DeckType.Room ? "Cards/Back/Room_Back" : "Cards/Back/Monster_Back");
        _root.gameObject.SetActive(true);
        _root.SetAsLastSibling();
        if (_rootGroup != null) { _rootGroup.alpha = 0f; _root.localScale = Vector3.one * 0.94f; } // aparece con un fundido (como la cadena)
        if (_toggleRoot != null) { _toggleRoot.gameObject.SetActive(true); if (!HudMenuUI.IsDocked(_toggleRoot)) _toggleRoot.SetAsLastSibling(); }
    }

    public void Hide()
    {
        _minimized = false;
        if (_toggleRoot != null) _toggleRoot.gameObject.SetActive(false);
        if (_root != null) _root.gameObject.SetActive(false);
        ClearDynamic();
        _cards = null;
    }

    /// <summary>Sprite de la carta que originó la ordenación (Sleight of Hand): el objeto con una habilidad RearrangeDeckTopEffect.</summary>
    private static Sprite FindSleightSprite()
    {
        var gm = GameManager.Instance;
        if (gm == null) return null;
        int local = NetworkGameBridge.Instance != null ? NetworkGameBridge.Instance.LocalPlayerIndex : -1;
        Sprite fallback = null;
        foreach (var p in gm.GetAllPlayers())
        {
            if (p == null) continue;
            foreach (var list in new[] { p.activeItems, p.passiveItems })
            {
                foreach (var it in list)
                {
                    if (!HasRearrangeEffect(it)) continue;
                    Sprite sp = it.frontSprite;
                    if (sp == null && !string.IsNullOrEmpty(it.frontSpritePath)) sp = Resources.Load<Sprite>(it.frontSpritePath);
                    if (sp == null) continue;
                    if (local < 0 || p.playerId == local) return sp;
                    if (fallback == null) fallback = sp;
                }
            }
        }
        return fallback;
    }

    private static bool HasRearrangeEffect(CardData item)
    {
        if (item == null) return false;
        if (item.abilities != null)
            foreach (var a in item.abilities)
                if (a != null && a.effects != null)
                    foreach (var e in a.effects) if (e is RearrangeDeckTopEffect) return true;
        if (item.sourceScriptableObject != null && item.sourceScriptableObject.effects != null)
            foreach (var e in item.sourceScriptableObject.effects) if (e is RearrangeDeckTopEffect) return true;
        return false;
    }

    /// <summary>Clic derecho sobre una carta del panel: vista previa (habitaciones, monstruos, tesoros, Loot...).</summary>
    private class RightClickPreview : MonoBehaviour, IPointerClickHandler
    {
        public CardData card;
        public void OnPointerClick(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Right || card == null) return;
            if (card.cardType == CardType.Room && RoomUI.Instance != null) RoomUI.Instance.ShowPreview(card);
            else if (CardPreviewUI.Instance != null) CardPreviewUI.Instance.ShowCardData(card, false, null);
        }
    }

    // ---------------------------------------------------------------- Minimizar

    private void Update()
    {
        if (_root == null || !_root.gameObject.activeSelf) return;
        if (_rootGroup != null)
        {
            // Fundido + leve escala al mostrarse / ocultarse (minimizar con clic afuera, el botón del menú o la tecla E)
            _rootGroup.alpha = Mathf.MoveTowards(_rootGroup.alpha, _minimized ? 0f : 1f, Time.unscaledDeltaTime / 0.2f);
            _root.localScale = Vector3.one * Mathf.Lerp(0.94f, 1f, _rootGroup.alpha);
            _rootGroup.blocksRaycasts = !_minimized && _rootGroup.alpha > 0.5f;
        }
        if (CardPreviewUI.Instance != null) CardPreviewUI.Instance.EnsureAbove(_root);
        bool previewOpen = PanelMinimizeUtil.IsAnyPreviewOpen();
        bool previewWasOpen = _previewWasOpen;
        _previewWasOpen = previewOpen;
        if (_minimized || !Input.GetMouseButtonDown(0) || previewOpen || previewWasOpen) return;
        if (PanelMinimizeUtil.IsEmptySpaceClick(_root, _toggleRoot)) _minimized = true;
    }

    private void BuildToggle(Canvas canvas)
    {
        var go = new GameObject("RearrangeToggle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        _toggleRoot = go.GetComponent<RectTransform>();
        _toggleRoot.SetParent(canvas.transform, false);
        _toggleRoot.anchorMin = _toggleRoot.anchorMax = new Vector2(0f, 1f);
        _toggleRoot.pivot = new Vector2(0f, 1f);
        _toggleRoot.anchoredPosition = new Vector2(26f, -26f);
        _toggleRoot.sizeDelta = new Vector2(92f, 92f);
        var bg = go.GetComponent<Image>();
        bg.sprite = PlayerBoardDisplay.GetCounterCircleSprite();
        bg.color = new Color(0.06f, 0.06f, 0.1f, 0.92f);
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = bg;
        btn.onClick.AddListener(() => _minimized = !_minimized);

        // Icono: la carta (dorso del mazo) en miniatura, un poco inclinada
        var iconGO = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        iconGO.transform.SetParent(_toggleRoot, false);
        var irt = iconGO.GetComponent<RectTransform>();
        irt.anchorMin = irt.anchorMax = new Vector2(0.5f, 0.5f);
        irt.sizeDelta = new Vector2(54f, 74f);
        
        _toggleIcon = iconGO.GetComponent<Image>();
        _toggleIcon.preserveAspect = true;
        _toggleIcon.raycastTarget = false;
        _toggleRoot.gameObject.SetActive(false);
        HudMenuUI.Dock(_toggleRoot, 2, canvas); // dentro del menú desplegable, junto al de la cadena
    }

    /// <summary>¿Hay una ventana de reordenar abierta (visible o minimizada)?</summary>
    public bool ToggleVisible => _toggleRoot != null && _toggleRoot.gameObject.activeSelf && _root != null && _root.gameObject.activeSelf;

    /// <summary>Tecla E: muestra / oculta la ventana.</summary>
    public void ToggleMinimized()
    {
        if (ToggleVisible) _minimized = !_minimized;
    }

    // ---------------------------------------------------------------- Acciones

    private void Submit()
    {
        if (_mode == 2 || (_mode == 1 && !_ouijaHasEvent))
        {
            if (_submitted) return;
            _picked.Clear();
            if (_mode == 1) _picked.Add(-1); // Ouija sin Eventos: ninguna elegida, todas al fondo
        }
        else if (_pickOne)
        {
            if (_submitted || _cards == null || _picked.Count != 1) return;
            // orden = [elegida, resto en su orden original]: el servidor manda las demás al fondo
            var ord = new List<int> { _picked[0] };
            for (int i = 0; i < _cards.Count; i++) if (i != _picked[0]) ord.Add(i);
            _picked.Clear(); _picked.AddRange(ord);
        }
        else if (_submitted || _cards == null || _picked.Count != _cards.Count) return;
        _submitted = true;
        foreach (var b in _buttonsRow.GetComponentsInChildren<Button>()) b.interactable = false;
        _hint.text = "Listo";
        if (GameManager.Instance != null) GameManager.Instance.RequestSubmitDeckOrder(_picked.ToArray());
    }

    private void OnSlotClicked(int index)
    {
        if (_submitted) return;
        if (_mode == 2 || (_mode == 1 && !_ouijaHasEvent)) return; // solo mirar
        if (_mode == 1 && (_cards == null || index < 0 || index >= _cards.Count || _cards[index] == null || _cards[index].monsterKind != MonsterKind.Event))
        {
            if (GameManager.Instance != null) GameManager.Instance.PlayDeniedFor(null); // Ouija Board: solo Eventos
            return;
        }
        if (_pickOne) { _picked.Clear(); _picked.Add(index); RefreshOrder(); return; }
        int at = _picked.IndexOf(index);
        if (at >= 0) _picked.RemoveAt(at); else _picked.Add(index);
        RefreshOrder();
    }

    private void RefreshOrder()
    {
        for (int i = 0; i < _badges.Count; i++)
        {
            int pos = _picked.IndexOf(i);
            _badges[i].text = pos >= 0 ? (pos + 1).ToString() : "";
            _badges[i].transform.parent.gameObject.SetActive(pos >= 0);
            bool selectable = _mode == 0 || (_mode == 1 && _cards != null && i < _cards.Count && _cards[i] != null && _cards[i].monsterKind == MonsterKind.Event);
            var slotImg = _badges[i].transform.parent != null && _badges[i].transform.parent.parent != null ? _badges[i].transform.parent.parent.GetComponent<Image>() : null;
            if (slotImg != null && _mode == 1) slotImg.color = selectable || !_ouijaHasEvent ? Color.white : new Color(0.55f, 0.55f, 0.55f, 1f); // Ouija: lo que no es Evento, apagado
            if (i < _slotBorders.Count && _slotBorders[i] != null) { if (pos >= 0 || !selectable) UIPulseBorder.Remove(_slotBorders[i]); else UIPulseBorder.Apply(_slotBorders[i].gameObject); }
        }
        if (_confirmButton != null) _confirmButton.interactable = _cards != null && (_mode == 2 || (_mode == 1 && !_ouijaHasEvent) || (_pickOne ? _picked.Count == 1 : _picked.Count == _cards.Count));
    }

    // ---------------------------------------------------------------- Construcción

    private void ClearDynamic()
    {
        _slotBorders.Clear();
        foreach (var go in _dynamic) if (go != null) Destroy(go);
        _dynamic.Clear();
        _badges.Clear();
        _confirmButton = null;
    }

    private bool EnsureUI()
    {
        if (_root != null) return true;

        Canvas canvas = null;
        if (CardPreviewUI.Instance != null && CardPreviewUI.Instance.previewContainer != null)
            canvas = CardPreviewUI.Instance.previewContainer.GetComponentInParent<Canvas>(true);
        if (canvas == null) canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null) return false;
        canvas = canvas.rootCanvas;

        var rootGO = new GameObject("DeckRearrangePanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
            typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        _root = rootGO.GetComponent<RectTransform>();
        _root.SetParent(canvas.transform, false);
        AboveHandCanvas.Apply(rootGO, 80); // por encima de la mano: las cartas no tapan sus botones
        _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 0.5f);
        _root.pivot = new Vector2(0.5f, 0.5f);
        _root.anchoredPosition = Vector2.zero;
        rootGO.GetComponent<Image>().color = new Color(0.02f, 0.02f, 0.03f, 0.96f); // igual de oscuro que el panel de la cadena
        var v = rootGO.GetComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(34, 34, 22, 22);
        v.spacing = 14f;
        v.childAlignment = TextAnchor.UpperCenter;
        v.childControlWidth = true;
        v.childControlHeight = true;
        v.childForceExpandWidth = true;
        v.childForceExpandHeight = false;
        var fit = rootGO.GetComponent<ContentSizeFitter>();
        fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        _title = CreateText(_root, "Title", 44f, 60f);
        _hint = CreateText(_root, "Hint", 26f, 36f);

        var contentGO = new GameObject("Content", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        _content = contentGO.GetComponent<RectTransform>();
        _content.SetParent(_root, false);
        var ch = contentGO.GetComponent<HorizontalLayoutGroup>();
        ch.spacing = 16f;
        ch.childAlignment = TextAnchor.MiddleCenter;
        ch.childControlWidth = true;
        ch.childControlHeight = true;
        ch.childForceExpandWidth = false;
        ch.childForceExpandHeight = false;
        contentGO.GetComponent<LayoutElement>().minHeight = 4f;

        var rowGO = new GameObject("Buttons", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        _buttonsRow = rowGO.GetComponent<RectTransform>();
        _buttonsRow.SetParent(_root, false);
        var h = rowGO.GetComponent<HorizontalLayoutGroup>();
        h.spacing = 14f;
        h.childAlignment = TextAnchor.MiddleCenter;
        h.childControlWidth = true;
        h.childControlHeight = true;
        h.childForceExpandWidth = false;
        h.childForceExpandHeight = false;
        rowGO.GetComponent<LayoutElement>().minHeight = 4f;
        _rootGroup = rootGO.AddComponent<CanvasGroup>();
        PanelMinimizeUtil.RegisterBlocker(_root, () => !_minimized);
        BuildToggle(canvas);

        _root.gameObject.SetActive(false);
        return true;
    }

    private static TextMeshProUGUI CreateText(Transform parent, string name, float size, float height)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        t.alignment = TextAlignmentOptions.Center;
        t.fontSize = size;
        t.color = Color.white;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        var outline = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (outline != null) t.fontSharedMaterial = outline;
        go.GetComponent<LayoutElement>().preferredHeight = height;
        return t;
    }


    private Button AddButton(string text, Color color, UnityEngine.Events.UnityAction onClick)
    {
        var go = new GameObject("Btn", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
        go.transform.SetParent(_buttonsRow, false);
        _dynamic.Add(go);
        var img = go.GetComponent<Image>();
        img.color = color;
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        var cb = btn.colors;
        cb.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.6f);
        btn.colors = cb;
        btn.onClick.AddListener(onClick);
        var le = go.GetComponent<LayoutElement>();
        le.preferredHeight = 58f;

        var tgo = new GameObject("Label", typeof(RectTransform));
        tgo.transform.SetParent(go.transform, false);
        var rt = tgo.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(16f, 4f); rt.offsetMax = new Vector2(-16f, -4f);
        var t = tgo.AddComponent<TextMeshProUGUI>();
        t.text = text;
        t.alignment = TextAlignmentOptions.Center;
        t.fontSize = 28f;
        t.color = Color.white;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        le.preferredWidth = Mathf.Max(170f, text.Length * 19f + 40f);
        return btn;
    }

    private void AddCardSlot(int index, CardData card)
    {
        var go = new GameObject("CardSlot", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
        go.transform.SetParent(_content, false);
        _dynamic.Add(go);
        var img = go.GetComponent<Image>();
        Sprite sp = card != null ? card.frontSprite : null;
        if (sp == null && card != null && !string.IsNullOrEmpty(card.frontSpritePath)) sp = Resources.Load<Sprite>(card.frontSpritePath);
        if (sp == null && card != null && card.sourceScriptableObject != null) sp = card.sourceScriptableObject.frontSprite;
        if (sp == null) Debug.LogWarning($"[DeckRearrangeUI] La carta '{(card != null ? card.cardName : "null")}' no tiene sprite frontal (cardId={(card != null ? card.cardId : -1)}).");
        img.sprite = sp;
        img.preserveAspect = true;
        img.color = Color.white;
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        var rc = go.AddComponent<RightClickPreview>();
        rc.card = card;
        _slotBorders.Add(UIPulseBorder.Apply(go));
        int captured = index;
        btn.onClick.AddListener(() => OnSlotClicked(captured));
        var le = go.GetComponent<LayoutElement>();
        le.preferredWidth = 190f;
        le.preferredHeight = 266f;

        // Insignia con el número de orden (círculo verde semitransparente + número blanco con borde)
        var badge = new GameObject("Badge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        badge.transform.SetParent(go.transform, false);
        var brt = badge.GetComponent<RectTransform>();
        brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 0.5f);
        brt.sizeDelta = new Vector2(84f, 84f);
        var bimg = badge.GetComponent<Image>();
        var circle = PlayerBoardDisplay.GetCounterCircleSprite();
        if (circle != null) bimg.sprite = circle;
        bimg.color = new Color(0.1f, 0.7f, 0.2f, 0.85f);
        bimg.raycastTarget = false;

        var tgo = new GameObject("Number", typeof(RectTransform));
        tgo.transform.SetParent(badge.transform, false);
        var trt = tgo.GetComponent<RectTransform>();
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
        trt.offsetMin = trt.offsetMax = Vector2.zero;
        var t = tgo.AddComponent<TextMeshProUGUI>();
        t.alignment = TextAlignmentOptions.Center;
        t.fontSize = 60f;
        t.color = Color.white;
        t.raycastTarget = false;
        var outline = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (outline != null) t.fontSharedMaterial = outline;
        _badges.Add(t);
        badge.SetActive(false);
    }
}
