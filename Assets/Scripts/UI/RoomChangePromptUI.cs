using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Consulta "¿Pasar de habitación?" (Sí/No) para quien recibe la recompensa de un monstruo. Runtime, sin prefab;
/// se adjunta al GameManager. La respuesta va a GameManager.RequestAnswerRoomChange (host directo, invitado por RPC).
/// </summary>
public class RoomChangePromptUI : MonoBehaviour
{
    public static RoomChangePromptUI Instance { get; private set; }

    private RectTransform _root;
    public bool IsOpen => _root != null && _root.gameObject.activeSelf;
    private TextMeshProUGUI _title;
    private bool _answered;
    private GameObject _buttonsRow;

    private void Awake() { Instance = this; }
    private void OnDestroy() { if (Instance == this) Instance = null; }

    public void Show(string roomName)
    {
        if (GameManager.Instance != null && GameManager.Instance.IsGameOver) return; // ya ganó alguien
        if (!EnsureUI()) return;
        _answered = false;
        _title.text = string.IsNullOrEmpty(roomName) ? "¿Pasar de habitación?" : $"¿Pasar de habitación?\n<size=60%>Actual: {roomName}</size>";
        if (_buttonsRow != null) _buttonsRow.SetActive(true);
        foreach (var b in _root.GetComponentsInChildren<Button>(true)) b.interactable = true;
        _root.gameObject.SetActive(true);
        _root.SetAsLastSibling();
    }

    /// <summary>Para los demás jugadores: aviso sin botones de que 'playerName' está decidiendo.</summary>
    public void ShowWaiting(string playerName)
    {
        if (GameManager.Instance != null && GameManager.Instance.IsGameOver) return;
        if (!EnsureUI()) return;
        _answered = true;
        _title.text = $"{playerName} está decidiendo\n<size=70%>si cambiar de habitación...</size>";
        if (_buttonsRow != null) _buttonsRow.SetActive(false);
        _root.gameObject.SetActive(true);
        _root.SetAsLastSibling();
    }

    public void Hide()
    {
        if (_root != null) _root.gameObject.SetActive(false);
    }

    private void Answer(bool yes)
    {
        if (_answered) return;
        _answered = true;
        foreach (var b in _root.GetComponentsInChildren<Button>(true)) b.interactable = false;
        if (GameManager.Instance != null) GameManager.Instance.RequestAnswerRoomChange(yes);
        Hide();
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

        var rootGO = new GameObject("RoomChangePrompt", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
            typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        _root = rootGO.GetComponent<RectTransform>();
        _root.SetParent(canvas.transform, false);
        AboveHandCanvas.Apply(rootGO, 80); // por encima de la mano: las cartas no tapan sus botones
        _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 0.5f);
        _root.pivot = new Vector2(0.5f, 0.5f);
        _root.anchoredPosition = Vector2.zero;
        rootGO.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.88f);
        var v = rootGO.GetComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(40, 40, 26, 26);
        v.spacing = 18f;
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
        _title.fontSize = 44f;
        _title.color = Color.white;
        _title.raycastTarget = false;
        _title.textWrappingMode = TextWrappingModes.NoWrap;
        var outline = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (outline != null) _title.fontSharedMaterial = outline;
        var tle = tgo.GetComponent<LayoutElement>();
        tle.preferredHeight = 120f;
        tle.preferredWidth = 520f;

        var rowGO = new GameObject("Buttons", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        rowGO.transform.SetParent(_root, false);
        var h = rowGO.GetComponent<HorizontalLayoutGroup>();
        h.spacing = 24f;
        h.childAlignment = TextAnchor.MiddleCenter;
        h.childControlWidth = true;
        h.childControlHeight = true;
        h.childForceExpandWidth = false;
        h.childForceExpandHeight = false;
        rowGO.GetComponent<LayoutElement>().minHeight = 4f;
        _buttonsRow = rowGO;

        AddButton(rowGO.transform, "Sí", new Color(0.2f, 0.65f, 0.25f, 1f), () => Answer(true));
        AddButton(rowGO.transform, "No", new Color(0.65f, 0.25f, 0.25f, 1f), () => Answer(false));

        _root.gameObject.SetActive(false);
        return true;
    }

    private static void AddButton(Transform parent, string text, Color color, UnityEngine.Events.UnityAction onClick)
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
        le.preferredHeight = 62f;
        le.preferredWidth = 190f;

        var lgo = new GameObject("Label", typeof(RectTransform));
        lgo.transform.SetParent(go.transform, false);
        var rt = lgo.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(12f, 4f); rt.offsetMax = new Vector2(-12f, -4f);
        var t = lgo.AddComponent<TextMeshProUGUI>();
        t.text = text;
        t.alignment = TextAlignmentOptions.Center;
        t.fontSize = 32f;
        t.color = Color.white;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
    }
}
