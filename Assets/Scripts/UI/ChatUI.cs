using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Chat de la partida: botón arriba (a la derecha del reloj) que abre un panel con el registro de lo que pasa en la partida
/// (GameManager.OnGameLog) y los mensajes de los jugadores (OnChatMessage). Abajo: campo de texto, botón de moneda (dar
/// monedas a otro jugador, en cualquier momento) y Enviar. El panel se puede arrastrar desde su título. Todo por código.
/// </summary>
public class ChatUI : MonoBehaviour
{
    public static ChatUI Instance { get; private set; }

    /// <summary>El jugador está escribiendo: los atajos de teclado del juego no deben dispararse.</summary>
    public static bool IsTyping => Instance != null && Instance._input != null && Instance._open && Instance._input.isFocused;

    private const int MaxLines = 250;
    private static readonly Vector2 ButtonPos = new Vector2(190f, -52f);
    private static readonly Vector2 PanelPos = new Vector2(140f, -100f);

    private Canvas _canvas;
    private TMP_FontAsset _font;
    private RectTransform _button, _panel, _content, _coinPopup;
    private CanvasGroup _group;
    private ScrollRect _scroll;
    private TMP_InputField _input;
    private TextMeshProUGUI _unreadText;
    private GameObject _unreadBadge;
    private int _unread;
    private bool _open;
    private bool _subscribed;
    private float _lastSendAt = -1f;
    private int _escFrame = -1;

    /// <summary>
    /// ESC para el resto del juego (previews, selecciones, descarte...): con el chat abierto (o recién cerrado con esta misma
    /// pulsación) no cuenta, así la primera ESC solo cierra el chat.
    /// </summary>
    public static bool EscPressed()
    {
        if (!Input.GetKeyDown(KeyCode.Escape)) return false;
        var c = Instance;
        if (c == null) return true;
        return !c._open && c._escFrame != Time.frameCount;
    }
    private readonly List<GameObject> _lines = new List<GameObject>();
    private bool _historyRequested;

    // Popup de monedas
    private readonly List<Button> _playerButtons = new List<Button>();
    private readonly List<PlayerData> _playerOptions = new List<PlayerData>();
    private PlayerData _giveTarget;
    private int _giveAmount = 1;
    private TextMeshProUGUI _amountText, _haveText;
    private Button _giveButton;

    public static void Ensure()
    {
        if (Instance != null) return;
        new GameObject("ChatUI").AddComponent<ChatUI>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        var gm = GameManager.Instance;
        if (_subscribed && gm != null) { gm.OnGameLog -= HandleLog; gm.OnChatMessage -= HandleChat; gm.OnChatHistoryReset -= RenderAll; }
    }

    private void Update()
    {
        if (!_subscribed && GameManager.Instance != null)
        {
            GameManager.Instance.OnGameLog += HandleLog;
            GameManager.Instance.OnChatMessage += HandleChat;
            GameManager.Instance.OnChatHistoryReset += RenderAll;
            _subscribed = true;
        }
        if (_canvas == null) Build();
        if (_canvas == null) return;

        // El botón aparece recién con el tablero (al terminar la presentación inicial), igual que el de almas globales
        var gmr = GameManager.Instance;
        bool ready = gmr != null && gmr.BonusSoulsButtonReady;
        if (_button.gameObject.activeSelf != ready) _button.gameObject.SetActive(ready);
        if (!ready) { if (_open) SetOpen(false); return; }
        // Cliente: pide al servidor todo lo que pasó antes (así el chat es igual para todos)
        var bridge = NetworkGameBridge.Instance;
        if (!_historyRequested && bridge != null && bridge.IsSpawned && !bridge.IsServer && bridge.LocalPlayerIndex >= 0)
        {
            _historyRequested = true;
            bridge.RequestChatHistoryServerRpc();
        }

        // Enter abre el chat y pone el cursor en el campo; Escape lo suelta (y con el campo vacío, cierra el panel)
        if (!IsTyping && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) && !_coinPopupOpen && Time.unscaledTime - _lastSendAt > 0.1f)
        {
            if (!_open) SetOpen(true);
            FocusInput();
        }
        // ESC con el chat abierto: cierra el popup de monedas o, si no hay, el chat. Esa pulsación no le llega a nada más (ver EscPressed)
        if (_open && Input.GetKeyDown(KeyCode.Escape))
        {
            _escFrame = Time.frameCount;
            if (_coinPopupOpen) CloseCoinPopup();
            else { Deselect(); SetOpen(false); }
        }
        if (_coinPopupOpen) RefreshCoinPopup();
    }

    // ---------------------------------------------------------------- Mensajes

    private static string FormatEntry(int playerIndex, string text)
    {
        if (playerIndex < 0) return $"<size=88%><color=#d6d6d6>{text}</color></size>";
        var gm = GameManager.Instance;
        var p = gm != null ? gm.GetPlayer(playerIndex) : null;
        return $"{GameManager.LogName(p)}<color=#ffffff>: {text}</color>";
    }

    /// <summary>Dibuja todo el historial (al construir el panel o cuando llega el historial del servidor).</summary>
    private void RenderAll()
    {
        if (_content == null) return;
        foreach (var l in _lines) if (l != null) Destroy(l);
        _lines.Clear();
        var gm = GameManager.Instance;
        if (gm == null) return;
        foreach (var e in gm.ChatHistory) AddLine(FormatEntry(e.player, e.text), false);
        ScrollToBottomSoon();
    }

    private void HandleLog(string line)
    {
        if (string.IsNullOrEmpty(line) || _content == null) return;
        AddLine(FormatEntry(-1, line));
    }

    private void HandleChat(int playerIndex, string text)
    {
        var gm = GameManager.Instance;
        var p = gm != null ? gm.GetPlayer(playerIndex) : null;
        if (_content != null) AddLine(FormatEntry(playerIndex, text));
        var me = gm != null ? gm.LocalChatPlayer() : null;
        if (!_open && (p == null || me == null || p != me))
        {
            _unread++;
            RefreshUnread(true);
        }
    }

    private void AddLine(string rich, bool scroll = true)
    {
        if (_content == null) return;
        bool atBottom = _scroll == null || _scroll.verticalNormalizedPosition <= 0.02f || _content.rect.height <= ((RectTransform)_scroll.viewport).rect.height;
        var t = NewText(_content, "Line", 22f, Color.white, TextAlignmentOptions.TopLeft);
        t.textWrappingMode = TextWrappingModes.Normal;
        t.text = rich;
        _lines.Add(t.gameObject);
        while (_lines.Count > MaxLines)
        {
            if (_lines[0] != null) Destroy(_lines[0]);
            _lines.RemoveAt(0);
        }
        if (scroll && atBottom) ScrollToBottomSoon();
    }

    private void ScrollToBottomSoon()
    {
        if (_scroll == null) return;
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(_content);
        _scroll.verticalNormalizedPosition = 0f;
    }

    private void RefreshUnread(bool punch)
    {
        if (_unreadBadge == null) return;
        _unreadBadge.SetActive(_unread > 0);
        if (_unreadText != null) _unreadText.text = _unread > 9 ? "9+" : _unread.ToString();
        if (punch && _button != null) { _button.DOKill(true); _button.DOPunchScale(Vector3.one * 0.25f, 0.35f, 6, 0.6f).SetUpdate(true); }
    }

    private void Send()
    {
        if (_input == null) return;
        _lastSendAt = Time.unscaledTime;
        string text = _input.text;
        _input.text = "";
        if (!string.IsNullOrWhiteSpace(text) && GameManager.Instance != null) GameManager.Instance.RequestSendChat(text);
        FocusInput();
    }

    private static void Deselect()
    {
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    }

    private void FocusInput()
    {
        if (_input == null) return;
        _input.Select();
        _input.ActivateInputField();
    }

    // ---------------------------------------------------------------- Abrir / cerrar

    private void SetOpen(bool open)
    {
        if (_panel == null) return;
        _open = open;
        _group.DOKill();
        _panel.DOKill();
        if (open)
        {
            _unread = 0;
            RefreshUnread(false);
            _panel.gameObject.SetActive(true);
            _group.alpha = 0f;
            _panel.localScale = Vector3.one * 0.92f;
            _group.DOFade(1f, 0.16f).SetUpdate(true);
            _panel.DOScale(1f, 0.2f).SetEase(Ease.OutBack).SetUpdate(true);
            ScrollToBottomSoon();
        }
        else
        {
            CloseCoinPopup();
            if (_input != null) _input.DeactivateInputField();
            _group.DOFade(0f, 0.12f).SetUpdate(true);
            _panel.DOScale(0.92f, 0.12f).SetUpdate(true).OnComplete(() => { if (!_open && _panel != null) _panel.gameObject.SetActive(false); });
        }
    }

    // ---------------------------------------------------------------- Dar monedas

    private bool _coinPopupOpen => _coinPopup != null && _coinPopup.gameObject.activeSelf;

    private void OpenCoinPopup()
    {
        var gm = GameManager.Instance;
        if (gm == null || _coinPopup == null) return;
        var me = gm.LocalChatPlayer();
        _playerOptions.Clear();
        foreach (var p in gm.GetAllPlayers()) if (p != null && p != me) _playerOptions.Add(p);
        var list = _coinPopup.Find("Players");
        foreach (var b in _playerButtons) if (b != null) Destroy(b.gameObject);
        _playerButtons.Clear();
        _giveTarget = _playerOptions.Count == 1 ? _playerOptions[0] : null;
        foreach (var p in _playerOptions)
        {
            var target = p;
            var b = NewButton(list, GameManager.LogName(p), 26f, new Color(1f, 1f, 1f, 0.1f), () => { _giveTarget = target; RefreshCoinPopup(); });
            b.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
            _playerButtons.Add(b);
        }
        _giveAmount = 1;
        _coinPopup.gameObject.SetActive(true);
        _coinPopup.SetAsLastSibling();
        _coinPopup.DOKill();
        _coinPopup.localScale = Vector3.one * 0.85f;
        _coinPopup.DOScale(1f, 0.18f).SetEase(Ease.OutBack).SetUpdate(true);
        RefreshCoinPopup();
    }

    private void CloseCoinPopup()
    {
        if (_coinPopup != null) _coinPopup.gameObject.SetActive(false);
    }

    private void RefreshCoinPopup()
    {
        var gm = GameManager.Instance;
        var me = gm != null ? gm.LocalChatPlayer() : null;
        int have = me != null ? me.coins : 0;
        _giveAmount = Mathf.Clamp(_giveAmount, 1, Mathf.Max(1, have));
        if (_amountText != null) _amountText.text = $"{_giveAmount}¢";
        if (_haveText != null) _haveText.text = have > 0 ? $"Tienes {have}¢" : "No tienes monedas";
        for (int i = 0; i < _playerButtons.Count && i < _playerOptions.Count; i++)
        {
            var img = _playerButtons[i] != null ? _playerButtons[i].GetComponent<Image>() : null;
            if (img != null) img.color = _playerOptions[i] == _giveTarget ? new Color(1f, 0.82f, 0.25f, 0.55f) : new Color(1f, 1f, 1f, 0.1f);
        }
        if (_giveButton != null) _giveButton.interactable = have > 0 && _giveTarget != null;
    }

    private void ConfirmGive()
    {
        var gm = GameManager.Instance;
        if (gm == null || _giveTarget == null || _giveAmount <= 0) return;
        gm.RequestGiveCoins(_giveTarget, _giveAmount);
        CloseCoinPopup();
    }

    // ---------------------------------------------------------------- Construcción

    private void Build()
    {
        Canvas canvas = null;
        if (CardPreviewUI.Instance != null && CardPreviewUI.Instance.previewContainer != null)
            canvas = CardPreviewUI.Instance.previewContainer.GetComponentInParent<Canvas>(true);
        if (canvas == null) canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null) return;
        _canvas = canvas.rootCanvas;
        _font = Resources.Load<TMP_FontAsset>("Fonts/LondrinaSolid-Regular SDF");

        // Botón (arriba, a la derecha del reloj)
        var go = new GameObject("ChatToggle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        _button = go.GetComponent<RectTransform>();
        _button.SetParent(_canvas.transform, false);
        _button.anchorMin = _button.anchorMax = new Vector2(0.5f, 1f);
        _button.pivot = new Vector2(0.5f, 0.5f);
        _button.anchoredPosition = ButtonPos;
        _button.sizeDelta = new Vector2(72f, 72f);
        var bg = go.GetComponent<Image>();
        var chatIcon = Resources.Load<Sprite>("Elementos/icon_chat"); // burbuja de texto
        bg.sprite = chatIcon != null ? chatIcon : PlayerBoardDisplay.GetCounterCircleSprite();
        bg.preserveAspect = true;
        if (chatIcon == null) bg.color = new Color(0.06f, 0.06f, 0.1f, 0.92f);
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = bg;
        btn.onClick.AddListener(() => { Deselect(); SetOpen(!_open); if (_open) FocusInput(); });
        AboveHandCanvas.Apply(go, 60); // el chat se puede usar con la partida en pausa (el aviso de pausa queda debajo)
        if (chatIcon == null) // sin icono: texto
        {
            var label = NewText(_button, "Label", 24f, Color.white, TextAlignmentOptions.Center);
            Stretch(label.rectTransform);
            label.text = "Chat";
        }

        var badge = NewRect("Unread", _button, typeof(CanvasRenderer), typeof(Image));
        badge.anchorMin = badge.anchorMax = new Vector2(1f, 1f);
        badge.anchoredPosition = new Vector2(-8f, -8f);
        badge.sizeDelta = new Vector2(32f, 32f);
        var bImg = badge.GetComponent<Image>();
        bImg.sprite = PlayerBoardDisplay.GetCounterCircleSprite();
        bImg.color = new Color(0.85f, 0.15f, 0.15f, 1f);
        bImg.raycastTarget = false;
        _unreadText = NewText(badge, "Count", 20f, Color.white, TextAlignmentOptions.Center);
        Stretch(_unreadText.rectTransform);
        _unreadBadge = badge.gameObject;
        _unreadBadge.SetActive(false);

        // Panel
        _panel = NewRect("ChatPanel", _canvas.transform, typeof(CanvasRenderer), typeof(Image));
        _panel.anchorMin = _panel.anchorMax = new Vector2(0.5f, 1f);
        _panel.pivot = new Vector2(0f, 1f);
        _panel.anchoredPosition = PanelPos;
        _panel.sizeDelta = new Vector2(580f, 470f);
        var pImg = _panel.GetComponent<Image>();
        pImg.color = new Color(0.03f, 0.03f, 0.05f, 0.9f);
        AboveHandCanvas.Apply(_panel.gameObject, 60);
        _group = _panel.gameObject.AddComponent<CanvasGroup>();

        // Título (se arrastra desde aquí) + cerrar
        var header = NewRect("Header", _panel, typeof(CanvasRenderer), typeof(Image));
        header.anchorMin = new Vector2(0f, 1f); header.anchorMax = new Vector2(1f, 1f);
        header.pivot = new Vector2(0.5f, 1f);
        header.sizeDelta = new Vector2(0f, 44f);
        header.anchoredPosition = Vector2.zero;
        header.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.06f);
        header.gameObject.AddComponent<DragHandle>().target = _panel;
        var title = NewText(header, "Title", 26f, Color.white, TextAlignmentOptions.MidlineLeft);
        Stretch(title.rectTransform);
        title.rectTransform.offsetMin = new Vector2(14f, 0f);
        title.text = "Chat de la partida";
        var close = NewButton(header, "X", 26f, new Color(1f, 1f, 1f, 0.08f), () => SetOpen(false));
        var crt = (RectTransform)close.transform;
        crt.anchorMin = crt.anchorMax = new Vector2(1f, 0.5f);
        crt.pivot = new Vector2(1f, 0.5f);
        crt.sizeDelta = new Vector2(40f, 36f);
        crt.anchoredPosition = new Vector2(-4f, 0f);

        // Registro con scroll
        var scrollGO = NewRect("Scroll", _panel, typeof(CanvasRenderer), typeof(Image), typeof(ScrollRect));
        scrollGO.anchorMin = Vector2.zero; scrollGO.anchorMax = Vector2.one;
        scrollGO.offsetMin = new Vector2(8f, 64f); scrollGO.offsetMax = new Vector2(-8f, -50f);
        scrollGO.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.25f);
        var viewport = NewRect("Viewport", scrollGO, typeof(RectMask2D));
        Stretch(viewport);
        _content = NewRect("Content", viewport, typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        _content.anchorMin = new Vector2(0f, 1f); _content.anchorMax = new Vector2(1f, 1f);
        _content.pivot = new Vector2(0.5f, 1f);
        _content.sizeDelta = Vector2.zero;
        var v = _content.GetComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(10, 10, 6, 6);
        v.spacing = 3f;
        v.childAlignment = TextAnchor.UpperLeft;
        v.childControlWidth = v.childControlHeight = true;
        v.childForceExpandWidth = true;
        v.childForceExpandHeight = false;
        _content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        _scroll = scrollGO.GetComponent<ScrollRect>();
        _scroll.viewport = viewport;
        _scroll.content = _content;
        _scroll.horizontal = false;
        _scroll.movementType = ScrollRect.MovementType.Clamped;
        _scroll.scrollSensitivity = 30f;

        // Fila de abajo: campo de texto, moneda, Enviar
        var send = NewButton(_panel, "Enviar", 24f, new Color(0.2f, 0.55f, 0.25f, 1f), Send);
        var srt = (RectTransform)send.transform;
        srt.anchorMin = srt.anchorMax = new Vector2(1f, 0f);
        srt.pivot = new Vector2(1f, 0f);
        srt.sizeDelta = new Vector2(100f, 48f);
        srt.anchoredPosition = new Vector2(-8f, 8f);

        var coinGO = NewRect("Coin", _panel, typeof(CanvasRenderer), typeof(Image), typeof(Button));
        coinGO.anchorMin = coinGO.anchorMax = new Vector2(1f, 0f);
        coinGO.pivot = new Vector2(1f, 0f);
        coinGO.sizeDelta = new Vector2(48f, 48f);
        coinGO.anchoredPosition = new Vector2(-116f, 8f);
        var coinImg = coinGO.GetComponent<Image>();
        coinImg.sprite = Resources.Load<Sprite>("Elementos/coin_icon");
        coinImg.preserveAspect = true;
        if (coinImg.sprite == null) coinImg.color = new Color(1f, 0.8f, 0.2f, 1f);
        var coinBtn = coinGO.GetComponent<Button>();
        coinBtn.targetGraphic = coinImg;
        coinBtn.onClick.AddListener(() => { Deselect(); if (_coinPopupOpen) CloseCoinPopup(); else OpenCoinPopup(); });

        _input = NewInput(_panel);
        var irt = (RectTransform)_input.transform;
        irt.anchorMin = new Vector2(0f, 0f); irt.anchorMax = new Vector2(1f, 0f);
        irt.pivot = new Vector2(0f, 0f);
        irt.offsetMin = new Vector2(8f, 8f);
        irt.offsetMax = new Vector2(-174f, 56f);
        _input.onSubmit.AddListener(_ => Send());

        BuildCoinPopup();
        PanelMinimizeUtil.RegisterBlocker(_panel, () => _open);
        _panel.gameObject.SetActive(false);
        _button.gameObject.SetActive(false);
        RenderAll(); // lo que ya pasó antes de construir el panel
    }

    private void BuildCoinPopup()
    {
        _coinPopup = NewRect("GiveCoins", _panel, typeof(CanvasRenderer), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        _coinPopup.anchorMin = _coinPopup.anchorMax = new Vector2(1f, 0f);
        _coinPopup.pivot = new Vector2(1f, 0f);
        _coinPopup.anchoredPosition = new Vector2(-8f, 62f);
        _coinPopup.GetComponent<Image>().color = new Color(0.08f, 0.07f, 0.04f, 0.98f);
        var v = _coinPopup.GetComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(16, 16, 12, 14);
        v.spacing = 8f;
        v.childControlWidth = v.childControlHeight = true;
        v.childForceExpandWidth = true;
        v.childForceExpandHeight = false;
        var fit = _coinPopup.GetComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        fit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        _coinPopup.sizeDelta = new Vector2(300f, 0f);

        var title = NewText(_coinPopup, "Title", 26f, new Color(1f, 0.85f, 0.35f), TextAlignmentOptions.Center);
        title.text = "Dar monedas a...";
        title.gameObject.AddComponent<LayoutElement>().preferredHeight = 34f;

        var players = NewRect("Players", _coinPopup, typeof(VerticalLayoutGroup));
        var pv = players.GetComponent<VerticalLayoutGroup>();
        pv.spacing = 6f;
        pv.childControlWidth = pv.childControlHeight = true;
        pv.childForceExpandWidth = true;
        pv.childForceExpandHeight = false;

        var row = NewRect("Amount", _coinPopup, typeof(HorizontalLayoutGroup));
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = 48f;
        var h = row.GetComponent<HorizontalLayoutGroup>();
        h.spacing = 10f;
        h.childAlignment = TextAnchor.MiddleCenter;
        h.childControlWidth = h.childControlHeight = true;
        h.childForceExpandWidth = false;
        h.childForceExpandHeight = true;
        var minus = NewButton(row, "-", 30f, new Color(1f, 1f, 1f, 0.12f), () => { _giveAmount--; RefreshCoinPopup(); });
        minus.gameObject.AddComponent<LayoutElement>().preferredWidth = 48f;
        _amountText = NewText(row, "Value", 30f, Color.white, TextAlignmentOptions.Center);
        _amountText.gameObject.AddComponent<LayoutElement>().preferredWidth = 90f;
        var plus = NewButton(row, "+", 30f, new Color(1f, 1f, 1f, 0.12f), () => { _giveAmount++; RefreshCoinPopup(); });
        plus.gameObject.AddComponent<LayoutElement>().preferredWidth = 48f;

        _haveText = NewText(_coinPopup, "Have", 20f, new Color(0.8f, 0.8f, 0.8f), TextAlignmentOptions.Center);
        _haveText.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

        var actions = NewRect("Actions", _coinPopup, typeof(HorizontalLayoutGroup));
        actions.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
        var ah = actions.GetComponent<HorizontalLayoutGroup>();
        ah.spacing = 10f;
        ah.childControlWidth = ah.childControlHeight = true;
        ah.childForceExpandWidth = ah.childForceExpandHeight = true;
        NewButton(actions, "Cancelar", 24f, new Color(1f, 1f, 1f, 0.12f), CloseCoinPopup);
        _giveButton = NewButton(actions, "Dar", 24f, new Color(0.8f, 0.6f, 0.1f, 1f), ConfirmGive);
        var cb = _giveButton.colors;
        cb.disabledColor = new Color(0.4f, 0.4f, 0.4f, 0.6f);
        _giveButton.colors = cb;

        _coinPopup.gameObject.SetActive(false);
    }

    private TMP_InputField NewInput(RectTransform parent)
    {
        var box = NewRect("Input", parent, typeof(CanvasRenderer), typeof(Image));
        box.gameObject.SetActive(false); // el InputField se agrega ya configurado (su OnEnable necesita el texto y el viewport)
        box.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.1f);
        var area = NewRect("TextArea", box, typeof(RectMask2D));
        Stretch(area);
        area.offsetMin = new Vector2(12f, 4f); area.offsetMax = new Vector2(-12f, -4f);
        var ph = NewText(area, "Placeholder", 22f, new Color(1f, 1f, 1f, 0.4f), TextAlignmentOptions.MidlineLeft);
        Stretch(ph.rectTransform);
        ph.text = "Escribe un mensaje...";
        var text = NewText(area, "Text", 22f, Color.white, TextAlignmentOptions.MidlineLeft);
        Stretch(text.rectTransform);
        text.richText = false;
        var input = box.gameObject.AddComponent<TMP_InputField>();
        input.textViewport = area;
        input.textComponent = text;
        input.placeholder = ph;
        if (_font != null) input.fontAsset = _font;
        input.pointSize = 22f;
        input.characterLimit = 200;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.richText = false;
        input.caretColor = Color.white;
        input.customCaretColor = true;
        input.selectionColor = new Color(1f, 0.84f, 0.2f, 0.35f);
        box.gameObject.SetActive(true);
        return input;
    }

    // ---------------------------------------------------------------- Utilidades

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

    private TextMeshProUGUI NewText(Transform parent, string name, float size, Color color, TextAlignmentOptions align)
    {
        var rt = NewRect(name, parent);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (_font != null) t.font = _font;
        t.alignment = align;
        t.fontSize = size;
        t.color = color;
        t.raycastTarget = false;
        t.richText = true;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        return t;
    }

    private Button NewButton(Transform parent, string label, float size, Color color, UnityEngine.Events.UnityAction onClick)
    {
        var rt = NewRect("Button", parent, typeof(CanvasRenderer), typeof(Image), typeof(Button));
        var img = rt.GetComponent<Image>();
        img.color = color;
        var b = rt.GetComponent<Button>();
        b.targetGraphic = img;
        b.onClick.AddListener(Deselect); // un botón seleccionado se "pulsaría" con Enter en vez de abrir/usar el chat
        b.onClick.AddListener(onClick);
        var t = NewText(rt, "Label", size, Color.white, TextAlignmentOptions.Center);
        Stretch(t.rectTransform);
        t.text = label;
        return b;
    }

    /// <summary>Arrastrar el panel desde su título.</summary>
    private class DragHandle : MonoBehaviour, IDragHandler
    {
        public RectTransform target;
        public void OnDrag(PointerEventData e)
        {
            if (target == null) return;
            var c = target.GetComponentInParent<Canvas>();
            float s = c != null && c.rootCanvas != null ? c.rootCanvas.scaleFactor : 1f;
            target.anchoredPosition += e.delta / Mathf.Max(0.01f, s);
        }
    }
}
