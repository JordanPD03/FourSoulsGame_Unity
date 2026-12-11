using System;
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
        if (_waitDeadline > 0f && Time.unscaledTime > _waitDeadline) { _waitDeadline = 0f; Hide(); }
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
        SetCard(card);
        if (_pickRow != null) _pickRow.SetActive(false);
        if (_yesButton != null) _yesButton.SetActive(true);
        if (_buttonsRow != null) _buttonsRow.SetActive(true);
        foreach (var b in _root.GetComponentsInChildren<Button>(true)) b.interactable = true;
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
        _waitDeadline = Time.unscaledTime + 40f;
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
        if (_root == null || _title == null || _titleLayout == null) return;
        _title.fontSize = compact ? 40f : 54f;
        _titleLayout.preferredHeight = compact ? 100f : 170f;
        _titleLayout.preferredWidth = compact ? 900f : 1100f;
        _root.anchoredPosition = compact ? new Vector2(0f, -290f) : Vector2.zero;
    }

    public void Hide()
    {
        _waitDeadline = 0f;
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

    /// <summary>El jugador elige UNA carta de la lista (borde verde pulsante, como el resto de selecciones) o cancela. onPick recibe el índice, o -1 si cancela.</summary>
    public void ShowPicker(System.Collections.Generic.List<CardData> cards, string title, string cancelText, Action<int> onPick)
    {
        if (cards == null) return;
        var sprites = new System.Collections.Generic.List<Sprite>();
        foreach (var c in cards) sprites.Add(SpriteOf(c));
        ShowPicker(sprites, title, cancelText, onPick);
    }

    /// <summary>Igual, con las imágenes ya resueltas. cancelText null = sin botón de cancelar (elección obligatoria).</summary>
    public void ShowPicker(System.Collections.Generic.List<Sprite> cards, string title, string cancelText, Action<int> onPick)
    {
        if (!EnsureUI() || cards == null) return;
        _answered = false;
        _waitDeadline = 0f;
        _rootImage.raycastTarget = true;
        _onAnswer = _ => onPick?.Invoke(-1);
        SetCompact(false);
        _title.text = title;
        _noLabel.text = cancelText ?? "";
        _cardImage.gameObject.SetActive(false);
        if (_yesButton != null) _yesButton.SetActive(false);
        if (_buttonsRow != null) _buttonsRow.SetActive(cancelText != null);
        foreach (var b in _root.GetComponentsInChildren<Button>(true)) b.interactable = true;

        foreach (Transform child in _pickRow.transform) Destroy(child.gameObject);
        for (int i = 0; i < cards.Count; i++)
        {
            int index = i;
            var go = new GameObject("Pick", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(_pickRow.transform, false);
            var img = go.GetComponent<Image>();
            img.sprite = cards[i];
            img.preserveAspect = true;
            go.GetComponent<Button>().targetGraphic = img;
            go.GetComponent<Button>().onClick.AddListener(() => AnswerPick(index, onPick));
            var le = go.GetComponent<LayoutElement>();
            le.preferredWidth = 330f; le.preferredHeight = 460f;
            UIPulseBorder.Apply(go, 6f);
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

    private void SetCard(CardData card)
    {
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
        t.color = Color.white;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        return t;
    }
}
