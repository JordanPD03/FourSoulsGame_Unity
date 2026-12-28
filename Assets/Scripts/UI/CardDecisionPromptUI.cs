using System;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Consulta Sí/No sobre una carta visible (p.ej. Golden Horseshoe: "¿poner esta carta en el fondo del mazo?"). Runtime, sin prefab.
/// Los demás jugadores ven solo un aviso de espera (ShowWaiting). La respuesta va por el callback que pasa quien la muestra.
/// </summary>
public class CardDecisionPromptUI : MonoBehaviour
{
    private static CardDecisionPromptUI _instance;
    public static CardDecisionPromptUI Instance
    {
        get
        {
            if (_instance == null)
            {
                var go = new GameObject("CardDecisionPromptUI");
                _instance = go.AddComponent<CardDecisionPromptUI>();
            }
            return _instance;
        }
    }

    /// <summary>true mientras hay un panel de decisión (elegir cartas, botones...) abierto.</summary>
    public static bool IsOpen => _instance != null && _instance._root != null && _instance._root.gameObject.activeSelf;

    private RectTransform _root;
    private TextMeshProUGUI _title;
    private Image _cardImage;
    private GameObject _buttonsRow;
    private GameObject _pickRow;
    private GameObject _yesButton;
    private TextMeshProUGUI _yesLabel, _noLabel;
    private Action<bool> _onAnswer;
    private bool _answered;
    private Image _rootImage;
    private LayoutElement _titleLayout;
    private float _waitDeadline; // el aviso de espera se oculta solo (por si el cierre no llega por red)

    private void OnDestroy() { if (_instance == this) _instance = null; }

    private void Update()
    {
        if (_waitDeadline > 0f && GameClock.Now > _waitDeadline) { _waitDeadline = 0f; Hide(); }
    }

    public void Show(CardData card, string title, string yesText, string noText, Action<bool> onAnswer)
    {
        if (!EnsureUI()) return;
        _answered = false;
        _waitDeadline = 0f;
        _rootImage.raycastTarget = true;
        _onAnswer = onAnswer;
        SetCompact(false);
        _title.text = title;
        _yesLabel.text = yesText;
        _noLabel.text = noText;
        if (_noLabel.transform.parent != null) _noLabel.transform.parent.gameObject.SetActive(!string.IsNullOrEmpty(noText)); // sin "No": consulta de solo lectura
        SetCard(card);
        if (_pickRow != null) _pickRow.SetActive(false);
        if (_yesButton != null) _yesButton.SetActive(true);
        if (_buttonsRow != null) _buttonsRow.SetActive(true);
        foreach (var b in _root.GetComponentsInChildren<Button>(true)) b.interactable = true;
        _root.gameObject.SetActive(true);
        _root.SetAsLastSibling();
    }

    /// <summary>Para los demás jugadores: una carta revelada a todos (Cheese Grater), sin botones.</summary>
    public void ShowReveal(CardData card, string message)
    {
        if (!EnsureUI()) return;
        _answered = true;
        _onAnswer = null;
        SetCompact(false);
        _title.text = message;
        _rootImage.raycastTarget = false;
        _waitDeadline = GameClock.Now + GameClock.NoLimit;
        SetCard(card);
        if (_pickRow != null) _pickRow.SetActive(false);
        if (_buttonsRow != null) _buttonsRow.SetActive(false);
        _root.gameObject.SetActive(true);
        _root.SetAsLastSibling();
    }

    /// <summary>Para los demás jugadores: solo el aviso (y la carta no se muestra).</summary>
    public void ShowWaiting(string message)
    {
        if (!EnsureUI()) return;
        _answered = true;
        _onAnswer = null;
        SetCompact(true);
        _title.text = message;
        _rootImage.raycastTarget = false;
        _waitDeadline = GameClock.Now + GameClock.NoLimit;
        if (_pickRow != null) _pickRow.SetActive(false);
        _cardImage.gameObject.SetActive(false);
        if (_buttonsRow != null) _buttonsRow.SetActive(false);
        _root.gameObject.SetActive(true);
        _root.SetAsLastSibling();
    }

    /// <summary>
    /// Aviso de espera: compacto y en la franja baja (encima de la mano), para no taparse con el panel de la cadena
    /// (centro de la pantalla) ni con el temporizador. Las consultas con botones vuelven al formato grande y centrado.
    /// </summary>
    private void SetCompact(bool compact)
    {
        if (_swapPanel != null) _swapPanel.SetActive(false);
        if (_root == null || _title == null || _titleLayout == null) return;
        _title.fontSize = compact ? 40f : 54f;
        _titleLayout.preferredHeight = compact ? 100f : 170f;
        _titleLayout.preferredWidth = compact ? 900f : 1100f;
        _root.anchoredPosition = compact ? new Vector2(0f, -290f) : Vector2.zero;
    }

    public void Hide()
    {
        _waitDeadline = 0f;
        ClearPreviewLift();
        if (_root != null) _root.gameObject.SetActive(false);
    }

    private static Sprite SpriteOf(CardData card)
    {
        if (card == null) return null;
        Sprite sp = card.frontSprite;
        if (sp == null && !string.IsNullOrEmpty(card.frontSpritePath)) sp = Resources.Load<Sprite>(card.frontSpritePath);
        if (sp == null && card.sourceScriptableObject != null) sp = card.sourceScriptableObject.frontSprite;
        return sp;
    }

    // ---------------------------------------------------------------- Intercambio (Incubus)

    private GameObject _swapPanel;
    private RectTransform _swapTop, _swapBottom;
    private TextMeshProUGUI _swapTopLabel, _swapBottomLabel;
    private static Sprite _arrowSprite;

    private static Sprite ArrowSprite()
    {
        if (_arrowSprite != null) return _arrowSprite;
        const int n = 64;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                bool on = y < 30 ? Mathf.Abs(x - 31.5f) < 10f : Mathf.Abs(x - 31.5f) < (1f - (y - 30) / 34f) * 31f; // flecha hacia arriba: vástago + punta
                px[y * n + x] = on ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
            }
        tex.SetPixels32(px);
        tex.Apply();
        _arrowSprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
        return _arrowSprite;
    }

    private void EnsureSwapPanel()
    {
        if (_swapPanel != null) return;
        _swapPanel = new GameObject("SwapPanel", typeof(RectTransform), typeof(VerticalLayoutGroup));
        _swapPanel.transform.SetParent(_root, false);
        _swapPanel.transform.SetSiblingIndex(1); // justo bajo el título
        var v = _swapPanel.GetComponent<VerticalLayoutGroup>();
        v.spacing = 6f; v.childAlignment = TextAnchor.UpperCenter;
        v.childControlWidth = true; v.childControlHeight = true; v.childForceExpandWidth = false; v.childForceExpandHeight = false;
        TextMeshProUGUI MakeLabel(string n)
        {
            var go = new GameObject(n, typeof(RectTransform), typeof(LayoutElement));
            go.transform.SetParent(_swapPanel.transform, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.alignment = TextAlignmentOptions.Center; t.fontSize = 34f; t.color = Color.white; t.raycastTarget = false;
            var outline = Resources.Load<Material>("Fonts/boi SDF Outline");
            if (outline != null) t.fontSharedMaterial = outline;
            go.GetComponent<LayoutElement>().preferredHeight = 44f;
            return t;
        }
        RectTransform MakeRow(string n)
        {
            var go = new GameObject(n, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(_swapPanel.transform, false);
            var h = go.GetComponent<HorizontalLayoutGroup>();
            h.spacing = 14f; h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            go.GetComponent<LayoutElement>().preferredHeight = 220f;
            return go.GetComponent<RectTransform>();
        }
        _swapTopLabel = MakeLabel("TopLabel");
        _swapTop = MakeRow("TopRow");
        _swapBottomLabel = MakeLabel("BottomLabel");
        _swapBottom = MakeRow("BottomRow");
    }

    /// <summary>
    /// Dos paneles: arriba las cartas del otro jugador (flecha verde hacia abajo en la elegida), abajo las propias (flecha roja hacia arriba).
    /// Se elige en cualquier orden; "Aceptar" se habilita cuando hay una de cada lado. onDone(iArriba, iAbajo); (-1,-1) = no intercambiar.
    /// </summary>
    public void ShowSwapPicker(System.Collections.Generic.List<CardData> theirs, System.Collections.Generic.List<CardData> mine, string title, string theirLabel, Action<int, int> onDone)
    {
        if (!EnsureUI() || theirs == null || mine == null) return;
        _answered = false;
        _waitDeadline = 0f;
        _rootImage.raycastTarget = true;
        SetCompact(false);
        EnsureSwapPanel();
        _title.text = title;
        _titleLayout.preferredHeight = 110f;
        _cardImage.gameObject.SetActive(false);
        if (_pickRow != null) _pickRow.SetActive(false);
        _swapTopLabel.text = theirLabel;
        _swapBottomLabel.text = "Tu mano";
        var yesBtn = _yesButton.GetComponent<Button>();
        _yesLabel.text = "Aceptar";
        _noLabel.text = "No intercambiar";
        if (_noLabel.transform.parent != null) _noLabel.transform.parent.gameObject.SetActive(true);
        _yesButton.SetActive(true);
        _buttonsRow.SetActive(true);
        foreach (var b in _root.GetComponentsInChildren<Button>(true)) b.interactable = true;
        yesBtn.interactable = false;

        int selTop = -1, selBottom = -1;
        _onAnswer = yes => { if (yes && selTop >= 0 && selBottom >= 0) onDone?.Invoke(selTop, selBottom); else onDone?.Invoke(-1, -1); };

        void Build(RectTransform row, System.Collections.Generic.List<CardData> cards, bool top)
        {
            foreach (Transform c in row) Destroy(c.gameObject);
            var markers = new System.Collections.Generic.List<GameObject>();
            for (int i = 0; i < cards.Count; i++)
            {
                int index = i;
                var go = new GameObject("Card", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
                go.transform.SetParent(row, false);
                var img = go.GetComponent<Image>();
                img.sprite = SpriteOf(cards[i]);
                img.preserveAspect = true;
                go.GetComponent<Button>().targetGraphic = img;
                var le = go.GetComponent<LayoutElement>();
                le.preferredWidth = 150f; le.preferredHeight = 210f;
                UIPulseBorder.Apply(go, 4f);

                var mgo = new GameObject("Marker", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                mgo.transform.SetParent(go.transform, false);
                var mrt = mgo.GetComponent<RectTransform>();
                mrt.anchorMin = mrt.anchorMax = new Vector2(0.5f, 0.5f);
                mrt.sizeDelta = new Vector2(96f, 96f);
                var mimg = mgo.GetComponent<Image>();
                mimg.sprite = ArrowSprite();
                mimg.raycastTarget = false;
                mimg.color = top ? new Color(0.2f, 0.95f, 0.3f, 1f) : new Color(0.95f, 0.2f, 0.2f, 1f);
                mrt.localRotation = top ? Quaternion.Euler(0f, 0f, 180f) : Quaternion.identity; // verde hacia abajo, roja hacia arriba
                mgo.SetActive(false);
                markers.Add(mgo);

                go.GetComponent<Button>().onClick.AddListener(() =>
                {
                    if (_answered) return;
                    if (top) selTop = index; else selBottom = index;
                    for (int k = 0; k < markers.Count; k++) markers[k].SetActive(k == index);
                    yesBtn.interactable = selTop >= 0 && selBottom >= 0;
                });
            }
        }
        Build(_swapTop, theirs, true);
        Build(_swapBottom, mine, false);
        _swapPanel.SetActive(true);
        _root.gameObject.SetActive(true);
        _root.SetAsLastSibling();
    }

    /// <summary>Eden: las 3 cartas se muestran por la espalda y se voltean de golpe; luego se elige una (obligatorio).</summary>
    public void ShowEdenReveal(System.Collections.Generic.List<CardData> cards, Action<int> onPick)
    {
        if (cards == null || cards.Count == 0) return;
        string title = "Eden\n<size=60%>Elige tu objeto inicial: será eterno</size>";
        var backs = new System.Collections.Generic.List<Sprite>();
        bool all = true;
        foreach (var c in cards)
        {
            Sprite b = c != null ? c.backSprite : null;
            if (b == null && c != null && c.sourceScriptableObject != null) b = c.sourceScriptableObject.backSprite;
            if (b == null) all = false;
            backs.Add(b);
        }
        if (!all) { ShowPicker(cards, title, null, onPick); return; }
        StartCoroutine(EdenRevealRoutine(cards, backs, title, onPick));
    }

    private System.Collections.IEnumerator EdenRevealRoutine(System.Collections.Generic.List<CardData> cards, System.Collections.Generic.List<Sprite> backs, string title, Action<int> onPick)
    {
        ShowPicker(backs, "Eden\n<size=60%>Se revelan tus opciones...</size>", null, _ => { });
        foreach (var b in _root.GetComponentsInChildren<Button>(true)) b.interactable = false;
        yield return new WaitForSecondsRealtime(1.3f);
        ShowPicker(cards, title, null, onPick);
        _pickRow.transform.DOPunchScale(Vector3.one * 0.08f, 0.35f, 8, 0.9f).SetUpdate(true); // las 3 se voltean de golpe
    }

    /// <summary>El jugador elige UNA carta de la lista (borde verde pulsante, como el resto de selecciones) o cancela. onPick recibe el índice, o -1 si cancela.</summary>
    public void ShowPicker(System.Collections.Generic.List<CardData> cards, string title, string cancelText, Action<int> onPick)
    {
        if (cards == null) return;
        var sprites = new System.Collections.Generic.List<Sprite>();
        foreach (var c in cards) sprites.Add(SpriteOf(c));
        ShowPicker(sprites, title, cancelText, onPick);
    }

    /// <summary>Solo mirar (The World / Mom's Eye): cuadrícula de 5 columnas con scroll lateral; clic en una carta = vista previa; "Ok" cierra.</summary>
    public void ShowCardViewer(System.Collections.Generic.List<CardData> cards, string title, string okText, Action onDone)
    {
        if (cards == null) return;
        var sprites = new System.Collections.Generic.List<Sprite>();
        foreach (var c in cards) sprites.Add(SpriteOf(c));
        ShowPicker(sprites, title, okText ?? "Ok", _ => onDone?.Invoke(), cards);
    }

    private void PreviewFromPicker(CardData card)
    {
        if (card == null || CardPreviewUI.Instance == null) return;
        CardPreviewUI.Instance.ShowCardData(card);
        // La vista previa por encima de este panel: este panel tiene su propio canvas anidado (orden alto) y la preview
        // vive en el canvas raíz, así que se le da al contenedor de la preview un canvas anidado por encima mientras el panel esté abierto
        var cont = CardPreviewUI.Instance.previewContainer;
        if (cont == null) return;
        var rootCanvas = cont.GetComponentInParent<Canvas>(true);
        if (rootCanvas != null) rootCanvas = rootCanvas.rootCanvas;
        Transform top = cont;
        while (top != null && top.parent != null && (rootCanvas == null || top.parent != rootCanvas.transform)) top = top.parent;
        if (top == null || top == _root || (rootCanvas != null && top == rootCanvas.transform)) return;
        if (_previewLift != null && _previewLift.transform == top) return;
        ClearPreviewLift();
        _previewLiftAddedCanvas = top.GetComponent<Canvas>() == null;
        _previewLiftAddedRaycaster = top.GetComponent<GraphicRaycaster>() == null;
        AboveHandCanvas.Apply(top.gameObject, 150); // este panel usa 100
        _previewLift = top.GetComponent<AboveHandCanvas>();
    }

    private AboveHandCanvas _previewLift;
    private bool _previewLiftAddedCanvas, _previewLiftAddedRaycaster;

    /// <summary>Quita el canvas temporal que subía la vista previa por encima de este panel.</summary>
    private void ClearPreviewLift()
    {
        if (_previewLift == null) return;
        var go = _previewLift.gameObject;
        Destroy(_previewLift);
        _previewLift = null;
        if (_previewLiftAddedRaycaster) { var gr = go.GetComponent<GraphicRaycaster>(); if (gr != null) Destroy(gr); }
        var c = go.GetComponent<Canvas>();
        if (c != null)
        {
            if (_previewLiftAddedCanvas) StartCoroutine(DestroyCanvasNextFrame(c)); // el raycaster depende del canvas: se borra después
            else c.overrideSorting = false;
        }
    }

    private System.Collections.IEnumerator DestroyCanvasNextFrame(Canvas c)
    {
        yield return null;
        if (c != null) Destroy(c);
    }

    /// <summary>Igual, con las imágenes ya resueltas. cancelText null = sin botón de cancelar (elección obligatoria).
    /// viewCards != null: solo mirar (siempre en cuadrícula; clic = vista previa; el botón cierra).</summary>
    public void ShowPicker(System.Collections.Generic.List<Sprite> cards, string title, string cancelText, Action<int> onPick, System.Collections.Generic.List<CardData> viewCards = null)
    {
        if (!EnsureUI() || cards == null) return;
        _answered = false;
        _waitDeadline = 0f;
        _rootImage.raycastTarget = true;
        _onAnswer = _ => onPick?.Invoke(-1);
        SetCompact(false);
        _title.text = title;
        _noLabel.text = cancelText ?? "";
        if (_noLabel.transform.parent != null) _noLabel.transform.parent.gameObject.SetActive(true);
        _cardImage.gameObject.SetActive(false);
        if (_yesButton != null) _yesButton.SetActive(false);
        if (_buttonsRow != null) _buttonsRow.SetActive(cancelText != null);
        foreach (var b in _root.GetComponentsInChildren<Button>(true)) b.interactable = true;

        foreach (Transform child in _pickRow.transform) Destroy(child.gameObject);
        // Más de 5 cartas (The Shovel con un descarte grande): cuadrícula de 5 columnas con scroll vertical a un lado
        const int Cols = 5;
        bool grid = cards.Count > Cols || viewCards != null;
        Transform pickParent = grid ? BuildPickGrid(Cols, cards.Count) : _pickRow.transform;
        for (int i = 0; i < cards.Count; i++)
        {
            int index = i;
            var go = new GameObject("Pick", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(pickParent, false);
            var img = go.GetComponent<Image>();
            img.sprite = cards[i];
            img.preserveAspect = true;
            go.GetComponent<Button>().targetGraphic = img;
            if (viewCards != null) go.GetComponent<Button>().onClick.AddListener(() => PreviewFromPicker(index < viewCards.Count ? viewCards[index] : null));
            else go.GetComponent<Button>().onClick.AddListener(() => AnswerPick(index, onPick));
            var le = go.GetComponent<LayoutElement>();
            if (grid) { le.preferredWidth = GridCardW; le.preferredHeight = GridCardH; }
            else { le.preferredWidth = 330f; le.preferredHeight = 460f; }
            if (viewCards == null) UIPulseBorder.Apply(go, 6f); // solo mirar: sin borde de "elige"
        }
        _pickRow.SetActive(true);
        _root.gameObject.SetActive(true);
        _root.SetAsLastSibling();
    }

    /// <summary>
    /// Elegir VARIAS cartas en orden (We Need To Go Deeper!): mismo panel que el de elegir una, pero cada clic marca/desmarca la carta
    /// y le pone encima su número (1 = la primera elegida). "confirmText" confirma la selección (puede ir vacía).
    /// </summary>
    public void ShowMultiOrderPicker(System.Collections.Generic.List<CardData> cards, string title, string confirmText, Action<System.Collections.Generic.List<int>> onDone)
    {
        if (!EnsureUI() || cards == null) return;
        var order = new System.Collections.Generic.List<int>();
        var badges = new System.Collections.Generic.List<GameObject>();
        System.Action refresh = null;
        ShowPicker(cards, title, confirmText ?? "Confirmar", _ => { });
        _onAnswer = _ => onDone?.Invoke(new System.Collections.Generic.List<int>(order));
        // Rehacer los clics de cada carta: marcar/desmarcar en vez de responder
        var picks = new System.Collections.Generic.List<Button>();
        foreach (var b in _pickRow.GetComponentsInChildren<Button>(true)) if (b.gameObject.name == "Pick") picks.Add(b);
        // Los botones del panel anterior siguen ahí hasta el final del frame (Destroy diferido): solo valen los últimos, los de estas cartas
        if (picks.Count > cards.Count) picks.RemoveRange(0, picks.Count - cards.Count);
        for (int i = 0; i < picks.Count; i++)
        {
            int index = i;
            var btn = picks[i];
            btn.onClick.RemoveAllListeners();
            btn.onClick.AddListener(() =>
            {
                if (_answered) return;
                if (order.Contains(index)) order.Remove(index); else order.Add(index);
                refresh?.Invoke();
            });
            // Número encima de la carta (oculto mientras no esté elegida)
            var badge = new GameObject("OrderBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
            badge.transform.SetParent(btn.transform, false);
            badge.GetComponent<LayoutElement>().ignoreLayout = true;
            var brt = (RectTransform)badge.transform;
            brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 1f);
            brt.pivot = new Vector2(0.5f, 0.5f);
            brt.sizeDelta = new Vector2(78f, 78f);
            brt.anchoredPosition = new Vector2(0f, -10f);
            var bimg = badge.GetComponent<Image>();
            bimg.color = new Color(0.12f, 0.62f, 0.22f, 0.95f);
            bimg.raycastTarget = false;
            var tgo = new GameObject("Num", typeof(RectTransform), typeof(TextMeshProUGUI));
            tgo.transform.SetParent(badge.transform, false);
            var trt = (RectTransform)tgo.transform;
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = Vector2.zero; trt.offsetMax = Vector2.zero;
            var tmp = tgo.GetComponent<TextMeshProUGUI>();
            if (_title != null) tmp.font = _title.font;
            tmp.fontSize = 52f;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
            tmp.raycastTarget = false;
            badge.SetActive(false);
            badges.Add(badge);
        }
        refresh = () =>
        {
            for (int i = 0; i < badges.Count; i++)
            {
                if (badges[i] == null || picks[i] == null) continue;
                int pos = order.IndexOf(i);
                badges[i].SetActive(pos >= 0);
                if (pos >= 0) badges[i].GetComponentInChildren<TextMeshProUGUI>(true).text = (pos + 1).ToString();
                var img = picks[i].GetComponent<Image>();
                if (img != null) img.color = pos >= 0 ? Color.white : new Color(0.8f, 0.8f, 0.8f, 1f);
            }
            _noLabel.text = order.Count > 0 ? $"{confirmText ?? "Confirmar"} ({order.Count})" : (confirmText ?? "Confirmar");
        };
        refresh();
    }

    private const float GridCardW = 230f, GridCardH = 320f, GridGap = 22f;

    /// <summary>Crea dentro de la fila de opciones un área con scroll (máscara + barra vertical a la derecha) y devuelve el contenido en cuadrícula.</summary>
    private Transform BuildPickGrid(int cols, int count)
    {
        int rows = Mathf.CeilToInt(count / (float)cols);
        float viewW = cols * GridCardW + (cols - 1) * GridGap + 24f;
        float viewH = Mathf.Min(rows, 2) * GridCardH + (Mathf.Min(rows, 2) - 1) * GridGap + 24f + (rows > 2 ? GridCardH * 0.3f : 0f); // con más de 2 filas se asoma la siguiente

        var holder = new GameObject("PickScroll", typeof(RectTransform), typeof(LayoutElement), typeof(HorizontalLayoutGroup));
        holder.transform.SetParent(_pickRow.transform, false);
        var hle = holder.GetComponent<LayoutElement>();
        hle.preferredWidth = viewW + 40f; hle.preferredHeight = viewH;
        var hh = holder.GetComponent<HorizontalLayoutGroup>();
        hh.spacing = 14f; hh.childControlWidth = true; hh.childControlHeight = true; hh.childForceExpandWidth = false; hh.childForceExpandHeight = true;

        var view = new GameObject("Viewport", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(RectMask2D), typeof(ScrollRect), typeof(LayoutElement));
        view.transform.SetParent(holder.transform, false);
        view.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.001f); // recibe la rueda del ratón
        view.GetComponent<LayoutElement>().preferredWidth = viewW;

        var content = new GameObject("Content", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
        content.transform.SetParent(view.transform, false);
        var crt = (RectTransform)content.transform;
        crt.anchorMin = new Vector2(0f, 1f); crt.anchorMax = new Vector2(1f, 1f); crt.pivot = new Vector2(0.5f, 1f);
        crt.anchoredPosition = Vector2.zero; crt.sizeDelta = Vector2.zero;
        var g = content.GetComponent<GridLayoutGroup>();
        g.cellSize = new Vector2(GridCardW, GridCardH); g.spacing = new Vector2(GridGap, GridGap);
        g.padding = new RectOffset(12, 12, 12, 12);
        g.constraint = GridLayoutGroup.Constraint.FixedColumnCount; g.constraintCount = cols;
        g.childAlignment = TextAnchor.UpperCenter;
        content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var sr = view.GetComponent<ScrollRect>();
        sr.content = crt; sr.horizontal = false; sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped; sr.scrollSensitivity = 40f;
        sr.viewport = (RectTransform)view.transform;

        if (rows > 2)
        {
            // Barra lateral
            var bar = new GameObject("Scrollbar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Scrollbar), typeof(LayoutElement));
            bar.transform.SetParent(holder.transform, false);
            bar.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.15f);
            bar.GetComponent<LayoutElement>().preferredWidth = 22f;
            var area = new GameObject("Area", typeof(RectTransform));
            area.transform.SetParent(bar.transform, false);
            var art = (RectTransform)area.transform;
            art.anchorMin = Vector2.zero; art.anchorMax = Vector2.one; art.offsetMin = new Vector2(3f, 3f); art.offsetMax = new Vector2(-3f, -3f);
            var handle = new GameObject("Handle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            handle.transform.SetParent(area.transform, false);
            var hrt = (RectTransform)handle.transform;
            hrt.offsetMin = Vector2.zero; hrt.offsetMax = Vector2.zero;
            handle.GetComponent<Image>().color = new Color(0.45f, 1f, 0.5f, 0.85f);
            var sb = bar.GetComponent<Scrollbar>();
            sb.handleRect = hrt; sb.targetGraphic = handle.GetComponent<Image>();
            sb.direction = Scrollbar.Direction.BottomToTop;
            sr.verticalScrollbar = sb;
            sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
        }
        return content.transform;
    }

    /// <summary>Opciones de texto (botones); las que tienen enabled=false salen en gris y no se pueden pulsar. Sin cancelar: si se agota el tiempo el servidor responde -1.</summary>
    public void ShowChoice(string title, string[] labels, bool[] enabled, Action<int> onPick, Sprite[] icons = null, int columns = 0, Color[] colors = null)
    {
        if (!EnsureUI() || labels == null) return;
        _answered = false;
        _waitDeadline = 0f;
        _rootImage.raycastTarget = true;
        _onAnswer = null;
        SetCompact(false);
        _title.text = title;
        _cardImage.gameObject.SetActive(false);
        if (_yesButton != null) _yesButton.SetActive(false);
        if (_buttonsRow != null) _buttonsRow.SetActive(false);
        foreach (Transform child in _pickRow.transform) Destroy(child.gameObject);
        // columns > 0 (Chaos Card: 2): las opciones van en una cuadrícula de filas en vez de una sola fila
        Transform gridCol = null; Transform curRow = null;
        if (columns > 0 && labels.Length > columns)
        {
            var colGO = new GameObject("Grid", typeof(RectTransform), typeof(VerticalLayoutGroup));
            colGO.transform.SetParent(_pickRow.transform, false);
            var vg = colGO.GetComponent<VerticalLayoutGroup>();
            vg.spacing = 24f; vg.childAlignment = TextAnchor.MiddleCenter;
            vg.childControlWidth = true; vg.childControlHeight = true;
            vg.childForceExpandWidth = false; vg.childForceExpandHeight = false;
            gridCol = colGO.transform;
        }
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            bool on = enabled == null || i >= enabled.Length || enabled[i];
            Transform parent = _pickRow.transform;
            if (gridCol != null)
            {
                if (i % columns == 0)
                {
                    var rowGO = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                    rowGO.transform.SetParent(gridCol, false);
                    var hg = rowGO.GetComponent<HorizontalLayoutGroup>();
                    hg.spacing = 30f; hg.childAlignment = TextAnchor.MiddleCenter;
                    hg.childControlWidth = true; hg.childControlHeight = true;
                    hg.childForceExpandWidth = false; hg.childForceExpandHeight = false;
                    curRow = rowGO.transform;
                }
                parent = curRow;
            }
            Color baseColor = colors != null && i < colors.Length ? colors[i] : new Color(0.2f, 0.45f, 0.75f, 1f); // color propio por opción (Flush!: monstruos rojo, tienda amarillo)
            var label = AddButton(parent, labels[i], on ? baseColor : new Color(0.38f, 0.38f, 0.4f, 1f), () => AnswerPick(index, onPick));
            var btn = label.transform.parent.GetComponent<Button>();
            btn.interactable = on;
            label.fontSize = labels.Length > 4 ? 44f : 36f;
            if (labels.Length <= 4 && (icons == null || i >= icons.Length || icons[i] == null))
            {
                // Textos largos (Devil Deal): se achican para caber en el botón en vez de recortarse
                label.enableAutoSizing = true;
                label.fontSizeMin = 18f;
                label.fontSizeMax = 36f;
            }
            label.textWrappingMode = TextWrappingModes.Normal;
            var le = label.transform.parent.GetComponent<LayoutElement>();
            le.preferredWidth = labels.Length > 4 ? 150f : 460f;
            le.preferredHeight = labels.Length > 4 ? 120f : 150f;
            if (!on) label.color = new Color(1f, 1f, 1f, 0.45f);
            if (icons != null && i < icons.Length && icons[i] != null)
            {
                // Cara de dado en lugar del número, con animación al pasar el mouse
                var bg = btn.GetComponent<Image>();
                bg.color = new Color(1f, 1f, 1f, 0f);
                btn.transition = Selectable.Transition.None;
                label.gameObject.SetActive(false);
                le.preferredWidth = 140f; le.preferredHeight = 140f;
                var iconGO = new GameObject("Face", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                iconGO.transform.SetParent(btn.transform, false);
                var irt = iconGO.GetComponent<RectTransform>();
                irt.anchorMin = Vector2.zero; irt.anchorMax = Vector2.one; irt.offsetMin = irt.offsetMax = Vector2.zero;
                var iimg = iconGO.GetComponent<Image>();
                iimg.sprite = icons[i]; iimg.preserveAspect = true; iimg.raycastTarget = false;
                if (!on) iimg.color = new Color(1f, 1f, 1f, 0.4f);
                btn.gameObject.AddComponent<DiceFaceHover>();
            }
        }
        _pickRow.SetActive(true);
        _root.gameObject.SetActive(true);
        _root.SetAsLastSibling();
    }

    private void AnswerPick(int index, Action<int> onPick)
    {
        if (_answered) return;
        _answered = true;
        foreach (var b in _root.GetComponentsInChildren<Button>(true)) b.interactable = false;
        _onAnswer = null;
        Hide();
        onPick?.Invoke(index);
    }

    // ---------------------------------------------------------------- Elegir una habilidad sobre la carta (Placebo / ? Card)

    private RectTransform _zoneRoot;
    private readonly System.Collections.Generic.List<Button> _zones = new System.Collections.Generic.List<Button>();

    /// <summary>
    /// Muestra 'card' grande con una zona clicable sobre cada habilidad de 'indices' (la fila impresa en la carta, como The Bible).
    /// Si una habilidad no tiene zona definida, se reparte el cuadro de texto entre ellas y se muestra su nombre.
    /// </summary>
    public void ShowAbilityPick(CardData card, string title, System.Collections.Generic.List<int> indices, Action<int> onPick)
    {
        if (!EnsureUI() || card == null || indices == null || indices.Count == 0) { onPick?.Invoke(-1); return; }
        _answered = false;
        _waitDeadline = 0f;
        _onAnswer = null;
        _rootImage.raycastTarget = true;
        SetCompact(false);
        _title.text = title;
        SetCard(card);
        if (_pickRow != null) _pickRow.SetActive(false);
        if (_buttonsRow != null) _buttonsRow.SetActive(false);

        if (_zoneRoot == null)
        {
            var zgo = new GameObject("AbilityZones", typeof(RectTransform));
            _zoneRoot = zgo.GetComponent<RectTransform>();
            _zoneRoot.SetParent(_cardImage.transform, false);
            _zoneRoot.anchorMin = Vector2.zero; _zoneRoot.anchorMax = Vector2.one;
            _zoneRoot.offsetMin = Vector2.zero; _zoneRoot.offsetMax = Vector2.zero;
        }
        while (_zones.Count < indices.Count) _zones.Add(CreateZone(_zones.Count));
        var abilities = card.abilities;
        int n = indices.Count;
        for (int z = 0; z < _zones.Count; z++)
        {
            bool used = z < n;
            _zones[z].gameObject.SetActive(used);
            if (!used) continue;
            int idx = indices[z];
            var ab = abilities != null && idx >= 0 && idx < abilities.Count ? abilities[idx] : null;
            bool hasY = ab != null && ab.cardRegionBottom > ab.cardRegionTop;
            float top = hasY ? ab.cardRegionTop : 0.64f + 0.28f * z / n;
            float bottom = hasY ? ab.cardRegionBottom : 0.64f + 0.28f * (z + 1) / n;
            bool hasX = ab != null && ab.cardRegionRight > ab.cardRegionLeft;
            float left = hasX ? ab.cardRegionLeft : 0.04f, right = hasX ? ab.cardRegionRight : 0.96f;
            var rt = (RectTransform)_zones[z].transform;
            rt.anchorMin = new Vector2(left, 1f - bottom); // la fracción es desde ARRIBA; los anchors, desde abajo
            rt.anchorMax = new Vector2(right, 1f - top);
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            var lbl = _zones[z].GetComponentInChildren<TextMeshProUGUI>(true);
            if (lbl != null)
            {
                lbl.text = ab != null ? ab.label : "";
                lbl.gameObject.SetActive(!hasY || right - left < 0.8f); // sin zona impresa (o fila partida): se ve el nombre
            }
            _zones[z].interactable = true;
            _zones[z].onClick.RemoveAllListeners();
            _zones[z].onClick.AddListener(() =>
            {
                if (_answered) return;
                _answered = true;
                Hide();
                onPick?.Invoke(idx);
            });
        }
        _zoneRoot.gameObject.SetActive(true);
        _zoneRoot.SetAsLastSibling();
        _root.gameObject.SetActive(true);
        _root.SetAsLastSibling();
    }

    private Button CreateZone(int i)
    {
        var go = new GameObject($"Zone_{i}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.transform.SetParent(_zoneRoot, false);
        var img = go.GetComponent<Image>();
        img.color = Color.white;
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        var cb = btn.colors;
        // Igual que las zonas de la preview (Incubus): invisible en reposo, se resalta al pasar el mouse
        cb.normalColor = new Color(1f, 1f, 1f, 0f);
        cb.highlightedColor = new Color(1f, 0.95f, 0.5f, 0.28f);
        cb.pressedColor = new Color(1f, 0.95f, 0.5f, 0.45f);
        cb.selectedColor = new Color(1f, 1f, 1f, 0f);
        cb.colorMultiplier = 1f;
        cb.fadeDuration = 0.08f;
        btn.colors = cb;
        var lgo = new GameObject("Label", typeof(RectTransform));
        lgo.transform.SetParent(go.transform, false);
        var lrt = lgo.GetComponent<RectTransform>();
        lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
        lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero;
        var t = lgo.AddComponent<TextMeshProUGUI>();
        t.alignment = TextAlignmentOptions.Center;
        t.fontSize = 30f;
        t.color = Color.white;
        t.raycastTarget = false;
        var mat = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (mat != null) t.fontSharedMaterial = mat;
        lgo.SetActive(false);
        return btn;
    }

    private void SetCard(CardData card)
    {
        if (_zoneRoot != null) _zoneRoot.gameObject.SetActive(false); // las zonas solo existen en ShowAbilityPick
        Sprite sp = null;
        if (card != null)
        {
            sp = card.frontSprite;
            if (sp == null && !string.IsNullOrEmpty(card.frontSpritePath)) sp = Resources.Load<Sprite>(card.frontSpritePath);
            if (sp == null && card.sourceScriptableObject != null) sp = card.sourceScriptableObject.frontSprite;
        }
        _cardImage.sprite = sp;
        _cardImage.gameObject.SetActive(sp != null);
    }

    private void Answer(bool yes)
    {
        if (_answered) return;
        _answered = true;
        foreach (var b in _root.GetComponentsInChildren<Button>(true)) b.interactable = false;
        var cb = _onAnswer;
        _onAnswer = null;
        Hide();
        cb?.Invoke(yes);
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

        var rootGO = new GameObject("CardDecisionPrompt", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
            typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        _root = rootGO.GetComponent<RectTransform>();
        _root.SetParent(canvas.transform, false);
        // Por encima del panel de la cadena y demás paneles: nunca queda tapado ni mezclado con otro texto
        // También por encima de la mano del jugador (sigue su orden aunque cambie): si no, las cartas tapaban los botones
        AboveHandCanvas.Apply(rootGO, 100);
        _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 0.5f);
        _root.pivot = new Vector2(0.5f, 0.5f);
        _root.anchoredPosition = Vector2.zero;
        _rootImage = rootGO.GetComponent<Image>();
        _rootImage.color = new Color(0.02f, 0.02f, 0.03f, 0.94f);
        var v = rootGO.GetComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(70, 70, 44, 44);
        v.spacing = 28f;
        v.childAlignment = TextAnchor.UpperCenter;
        v.childControlWidth = true;
        v.childControlHeight = true;
        v.childForceExpandWidth = true;
        v.childForceExpandHeight = false;
        var fit = rootGO.GetComponent<ContentSizeFitter>();
        fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var tgo = new GameObject("Title", typeof(RectTransform), typeof(LayoutElement));
        tgo.transform.SetParent(_root, false);
        _title = tgo.AddComponent<TextMeshProUGUI>();
        _title.alignment = TextAlignmentOptions.Center;
        _title.fontSize = 54f;
        _title.color = Color.white;
        _title.raycastTarget = false;
        _title.textWrappingMode = TextWrappingModes.Normal;
        var outline = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (outline != null) _title.fontSharedMaterial = outline;
        _titleLayout = tgo.GetComponent<LayoutElement>();
        var tle = _titleLayout;
        tle.preferredHeight = 170f;
        tle.preferredWidth = 1100f;

        var cgo = new GameObject("Card", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
        cgo.transform.SetParent(_root, false);
        _cardImage = cgo.GetComponent<Image>();
        _cardImage.preserveAspect = true;
        _cardImage.raycastTarget = false;
        var cle = cgo.GetComponent<LayoutElement>();
        cle.preferredHeight = 620f;
        cle.preferredWidth = 444f;

        var pickGO = new GameObject("Picks", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        pickGO.transform.SetParent(_root, false);
        var ph = pickGO.GetComponent<HorizontalLayoutGroup>();
        ph.spacing = 30f;
        ph.childAlignment = TextAnchor.MiddleCenter;
        ph.childControlWidth = true; ph.childControlHeight = true;
        ph.childForceExpandWidth = false; ph.childForceExpandHeight = false;
        pickGO.GetComponent<LayoutElement>().minHeight = 4f;
        _pickRow = pickGO;
        pickGO.SetActive(false);

        var rowGO = new GameObject("Buttons", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        rowGO.transform.SetParent(_root, false);
        var h = rowGO.GetComponent<HorizontalLayoutGroup>();
        h.spacing = 40f;
        h.childAlignment = TextAnchor.MiddleCenter;
        h.childControlWidth = true;
        h.childControlHeight = true;
        h.childForceExpandWidth = false;
        h.childForceExpandHeight = false;
        rowGO.GetComponent<LayoutElement>().minHeight = 4f;
        _buttonsRow = rowGO;

        _yesLabel = AddButton(rowGO.transform, "Sí", new Color(0.2f, 0.65f, 0.25f, 1f), () => Answer(true));
        _yesButton = _yesLabel.transform.parent.gameObject;
        _noLabel = AddButton(rowGO.transform, "No", new Color(0.65f, 0.25f, 0.25f, 1f), () => Answer(false));

        _root.gameObject.SetActive(false);
        return true;
    }

    private static TextMeshProUGUI AddButton(Transform parent, string text, Color color, UnityEngine.Events.UnityAction onClick)
    {
        var go = new GameObject("Btn", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        var cb = btn.colors;
        cb.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.6f);
        btn.colors = cb;
        btn.onClick.AddListener(onClick);
        var le = go.GetComponent<LayoutElement>();
        le.preferredHeight = 100f;
        le.preferredWidth = 340f;

        var lgo = new GameObject("Label", typeof(RectTransform));
        lgo.transform.SetParent(go.transform, false);
        var rt = lgo.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(12f, 4f); rt.offsetMax = new Vector2(-12f, -4f);
        var t = lgo.AddComponent<TextMeshProUGUI>();
        t.text = text;
        t.alignment = TextAlignmentOptions.Center;
        t.fontSize = 44f;
        t.enableAutoSizing = true; t.fontSizeMin = 22f; t.fontSizeMax = 44f; // el texto largo ("No intercambiar") se ajusta al botón
        t.color = Color.white;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        return t;
    }
}

/// <summary>Animación de hover para las caras de dado del selector: crece y se mece un poco.</summary>
public class DiceFaceHover : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler, UnityEngine.EventSystems.IPointerExitHandler
{
    private Button _btn;
    private void Awake() { _btn = GetComponent<Button>(); }
    public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData e)
    {
        if (_btn != null && !_btn.interactable) return;
        transform.DOKill();
        transform.DOScale(1.25f, 0.15f).SetUpdate(true).SetEase(DG.Tweening.Ease.OutBack);
        transform.DOPunchRotation(new Vector3(0f, 0f, 12f), 0.35f, 8, 0.8f).SetUpdate(true);
    }
    public void OnPointerExit(UnityEngine.EventSystems.PointerEventData e)
    {
        transform.DOKill();
        transform.DOScale(1f, 0.12f).SetUpdate(true);
        transform.localRotation = Quaternion.identity;
    }
    private void OnDisable() { transform.DOKill(); transform.localScale = Vector3.one; transform.localRotation = Quaternion.identity; }
}
