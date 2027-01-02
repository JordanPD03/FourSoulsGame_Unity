using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Menú de pausa de la partida (ESC): Reanudar · Opciones · [host] Guardar · [host] Pausar/Reanudar partida (también P, configurable) · Salir al menú
/// (con confirmación). También muestra el aviso de partida en pausa / esperando a un jugador desconectado y el estado de la carga
/// de un guardado. Abrir el menú NO pausa la partida: eso solo lo hace el host (P o el botón).
/// Se crea solo en la escena de la partida.
/// </summary>
[DefaultExecutionOrder(-500)] // lee ESC antes que el resto (para saber si había otra ventana abierta que lo use)
public class PauseMenuUI : MonoBehaviour
{
    private const string GameSceneName = "MainScene";
    public static PauseMenuUI Instance { get; private set; }
    public static bool IsOpen => Instance != null && Instance._menu != null && Instance._menu.gameObject.activeSelf;

    private TMP_FontAsset _font;
    private Material _outline;
    private RectTransform _blocker, _menu, _main, _options, _confirm, _controls;
    private ResolutionCombo _resCombo;
    private float _fsLabelHoldUntil;
    private TMP_Text _blockerText, _saveLabel, _pauseLabel, _saveStatus, _confirmText, _fullscreenLabel;
    private GameObject _saveBtn, _pauseBtn;
    private Camera _maskedCam;
    private int _savedMask;
    private float _saveStatusUntil;
    private RectTransform _panel; // el cuadro: más ancho en Opciones / Controles (las filas no quedan justas)
    private bool? _lastCanSave;
    private RectTransform _seatRow;
    private string _shownSeats;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += (s, m) => { if (s.name == GameSceneName) Ensure(); };
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == GameSceneName) Ensure();
    }

    public static void Ensure()
    {
        if (Instance != null) return;
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != GameSceneName) return;
        new GameObject("PauseMenuUI").AddComponent<PauseMenuUI>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    private void OnDestroy()
    {
        RestoreCameraMask();
        if (Instance == this) Instance = null;
    }

    private bool _built;

    private void TryBuild()
    {
        if (_built) return;
        Canvas canvas = null;
        if (CardPreviewUI.Instance != null && CardPreviewUI.Instance.previewContainer != null)
            canvas = CardPreviewUI.Instance.previewContainer.GetComponentInParent<Canvas>(true);
        if (canvas == null) canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null) return;
        _built = true;
        var root = canvas.rootCanvas.transform;
        _font = Resources.Load<TMP_FontAsset>("Fonts/boi SDF");
        _outline = Resources.Load<Material>("Fonts/boi SDF Outline");

        // ---- Aviso de pausa / espera / carga: tapa el tablero (no el chat) ----
        _blocker = NewRect("PauseBlocker", root, typeof(CanvasRenderer), typeof(Image));
        Stretch(_blocker);
        _blocker.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.55f);
        AboveHandCanvas.Apply(_blocker.gameObject, 50);
        _blockerText = NewText(_blocker, "", 54f);
        _blockerText.rectTransform.anchorMin = new Vector2(0.1f, 0.3f);
        _blockerText.rectTransform.anchorMax = new Vector2(0.9f, 0.7f);
        _blockerText.rectTransform.offsetMin = _blockerText.rectTransform.offsetMax = Vector2.zero;
        _blockerText.textWrappingMode = TextWrappingModes.Normal;
        // Fila con la carta de personaje de cada jugador de la partida guardada y su estado (listo / conectando / falta)
        _seatRow = NewRect("LoadSeats", _blocker);
        _seatRow.anchorMin = new Vector2(0f, 0.05f);
        _seatRow.anchorMax = new Vector2(1f, 0.67f);
        _seatRow.offsetMin = _seatRow.offsetMax = Vector2.zero;
        _blocker.gameObject.SetActive(false);

        // ---- Menú ----
        _menu = NewRect("PauseMenu", root, typeof(CanvasRenderer), typeof(Image));
        Stretch(_menu);
        _menu.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.7f);
        AboveHandCanvas.Apply(_menu.gameObject, 300);

        var panel = NewRect("Panel", _menu, typeof(CanvasRenderer), typeof(Image));
        panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
        panel.sizeDelta = new Vector2(720f, 760f);
        _panel = panel;
        panel.GetComponent<Image>().color = new Color(0.05f, 0.04f, 0.04f, 0.92f);

        _main = NewRect("Main", panel); Stretch(_main);
        var title = NewText(_main, "PAUSA", 72f);
        Place(title.rectTransform, 0.9f, 640f, 100f);
        AddOption(_main, "Reanudar", 0.76f, Close);
        AddOption(_main, "Opciones", 0.645f, () => Show(_options));
        _saveLabel = AddOption(_main, "Guardar partida", 0.53f, OnSave, 520f);
        _saveBtn = _saveLabel.transform.parent.gameObject;
        _saveStatus = NewText(_main, "", 28f);
        Place(_saveStatus.rectTransform, 0.465f, 680f, 40f);
        _saveStatus.color = new Color(0.8f, 0.8f, 0.8f);
        _pauseLabel = AddOption(_main, "Pausar partida", 0.38f, () => NetworkGameBridge.RequestTogglePause(), 620f);
        _pauseBtn = _pauseLabel.transform.parent.gameObject;
        AddOption(_main, "Salir al menú", 0.2f, OpenConfirm, 480f);

        _options = NewRect("Options", panel); Stretch(_options);
        var ot = NewText(_options, "OPCIONES", 64f);
        Place(ot.rectTransform, 0.9f, 640f, 90f);
        _fullscreenLabel = AddOption(_options, FullscreenText(Screen.fullScreen), 0.77f, () =>
        {
            bool on = !Screen.fullScreen;
            ScreenSettings.SetFullscreen(on); // ventana: con la resolución elegida (no del tamaño del monitor)
            _fullscreenLabel.text = FullscreenText(on); // se aplica al terminar el frame
            _fsLabelHoldUntil = Time.unscaledTime + 0.4f;
            DOVirtual.DelayedCall(0.15f, () => { if (_resCombo != null) _resCombo.Refresh(); }).SetUpdate(true);
        }, 660f);
        _resCombo = ResolutionCombo.Create(_options, new Vector2(0.5f, 0.675f), new Vector2(350f, 64f), _font, _outline, 42f, 48f);
        AddVolumeRow(_options, "Música", 0.56f, AudioManager.MusicVolume, AudioManager.SetMusicVolume);
        AddVolumeRow(_options, "Efectos", 0.41f, AudioManager.SfxVolume, AudioManager.SetSfxVolume);
        AddOption(_options, "Controles", 0.26f, () => Show(_controls));
        AddOption(_options, "Volver", 0.14f, () => Show(_main));

        // Controles: tabla Acción — Tecla (clic en una fila → "Presione una tecla para asignar")
        _controls = NewRect("Controls", panel); Stretch(_controls);
        var ct = NewText(_controls, "CONTROLES", 64f);
        Place(ct.rectTransform, 0.9f, 640f, 90f);
        var controls = ControlsTable.Create(_controls, new Vector2(0.5f, 0.3f), new Vector2(0.5f, 0.82f), 680f, _font, _outline, 30f);
        AddOption(_controls, "Restablecer", 0.22f, () => controls.ResetDefaults(), 460f);
        AddOption(_controls, "Volver", 0.1f, () => Show(_options));
        _controls.gameObject.SetActive(false);

        _confirm = NewRect("Confirm", panel, typeof(CanvasRenderer), typeof(Image)); Stretch(_confirm);
        _confirm.GetComponent<Image>().color = new Color(0.05f, 0.04f, 0.04f, 1f);
        _confirmText = NewText(_confirm, "", 44f);
        _confirmText.rectTransform.anchorMin = new Vector2(0.08f, 0.5f);
        _confirmText.rectTransform.anchorMax = new Vector2(0.92f, 0.85f);
        _confirmText.rectTransform.offsetMin = _confirmText.rectTransform.offsetMax = Vector2.zero;
        _confirmText.textWrappingMode = TextWrappingModes.Normal;
        AddOption(_confirm, "Sí, salir", 0.36f, ExitToMenu, 420f);
        AddOption(_confirm, "Cancelar", 0.22f, () => Show(_main), 420f);

        _menu.gameObject.SetActive(false);

        // ---- Aviso con "Aceptar" (p. ej. se perdió la conexión con el host): encima de todo ----
        _notice = NewRect("Notice", root, typeof(CanvasRenderer), typeof(Image));
        Stretch(_notice);
        _notice.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.75f);
        AboveHandCanvas.Apply(_notice.gameObject, 400);
        var npanel = NewRect("Panel", _notice, typeof(CanvasRenderer), typeof(Image));
        npanel.anchorMin = npanel.anchorMax = new Vector2(0.5f, 0.5f);
        npanel.sizeDelta = new Vector2(760f, 400f);
        npanel.GetComponent<Image>().color = new Color(0.05f, 0.04f, 0.04f, 0.95f);
        _noticeText = NewText(npanel, "", 46f);
        _noticeText.rectTransform.anchorMin = new Vector2(0.06f, 0.42f);
        _noticeText.rectTransform.anchorMax = new Vector2(0.94f, 0.92f);
        _noticeText.rectTransform.offsetMin = _noticeText.rectTransform.offsetMax = Vector2.zero;
        _noticeText.textWrappingMode = TextWrappingModes.Normal;
        AddOption(npanel, "Aceptar", 0.2f, OnNoticeOk, 360f);
        _notice.gameObject.SetActive(false);
        if (_pendingNotice != null) { var t = _pendingNotice; _pendingNotice = null; ShowNoticeNow(t); }
    }

    // ---------------------------------------------------------------- Aviso con "Aceptar"

    private RectTransform _notice;
    private TMP_Text _noticeText;
    private System.Action _noticeOk;
    private string _pendingNotice;
    public static bool NoticeOpen => Instance != null && Instance._notice != null && Instance._notice.gameObject.activeSelf;

    /// <summary>Muestra un aviso que tapa la partida (la congela) y llama a onOk al pulsar "Aceptar".
    /// Sin menú de pausa en la escena, llama a onOk directamente.</summary>
    public static void ShowNotice(string text, System.Action onOk)
    {
        var inst = Instance;
        if (inst == null) { onOk?.Invoke(); return; }
        inst._noticeOk = onOk;
        if (!inst._built) { inst._pendingNotice = text; return; }
        inst.ShowNoticeNow(text);
    }

    private void ShowNoticeNow(string text)
    {
        if (_menu != null) _menu.gameObject.SetActive(false);
        _noticeText.text = text;
        _notice.gameObject.SetActive(true);
        _notice.SetAsLastSibling();
        GameClock.SetPaused(true);
        Time.timeScale = 0f; // la partida quedó sin host: que nada siga corriendo detrás del aviso
        AudioManager.Play("cancel", 0.8f, 0f, 0.02f);
    }

    private void OnNoticeOk()
    {
        var ok = _noticeOk;
        _noticeOk = null;
        _notice.gameObject.SetActive(false);
        ok?.Invoke();
    }

    // ---------------------------------------------------------------- Entrada

    private void Update()
    {
        if (!_built) { TryBuild(); if (!_built) return; }

        if (KeyBindings.Down(KeyBindings.Action.Pause) && NetworkGameBridge.IsLocalHost && !ChatUI.IsTyping) NetworkGameBridge.RequestTogglePause();
        // Pantalla completa cambiada con su tecla: el texto de Opciones se mantiene al día
        if (IsOpen && _options.gameObject.activeSelf && Time.unscaledTime > _fsLabelHoldUntil)
        {
            var fs = FullscreenText(Screen.fullScreen);
            if (_fullscreenLabel.text != fs) { _fullscreenLabel.text = fs; if (_resCombo != null) _resCombo.Refresh(); }
        }
        if (KeyBindings.Capturing || ControlsTable.EscConsumedThisFrame) return; // esperando la tecla a asignar: ESC es para cancelar

        if (NoticeOpen) return; // solo se cierra con "Aceptar"

        if (Input.GetKeyDown(KeyCode.Escape) && !ChatUI.IsTyping)
        {
            if (IsOpen)
            {
                if (_controls.gameObject.activeSelf) Show(_options);
                else if (_confirm.gameObject.activeSelf || _options.gameObject.activeSelf) Show(_main);
                else Close();
            }
            else if (ChatUI.EscPressed() && !OtherWindowUsesEsc()) Open();
        }

        RefreshOverlay();
        if (IsOpen) RefreshHostButtons();
    }

    /// <summary>Ventanas que ya se cierran con ESC: esa pulsación es para ellas, no abre el menú.</summary>
    private static bool OtherWindowUsesEsc()
    {
        if (!string.IsNullOrEmpty(NetworkGameBridge.LoadStatusText)) return true;
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) return true;
        if (CardPreviewUI.Instance != null && CardPreviewUI.Instance.IsShowing) return true;
        if (ChainUI.Instance != null && ChainUI.Instance.IsSelecting) return true;
        if (DiscardBrowserUI.Instance != null && DiscardBrowserUI.Instance.IsOpen) return true;
        if (RoomUI.Instance != null && RoomUI.Instance.IsPreviewOpen) return true;
        if (DiscardPileUI.PickHandler != null) return true;
        if (CharacterSelectionUI.Instance != null && CharacterSelectionUI.Instance.IsPanelOpen) return true;
        return false;
    }

    private void LateUpdate()
    {
        // Con el menú abierto, en pausa o cargando: los clics no llegan a las cartas/monstruos del tablero
        bool block = IsOpen || NoticeOpen || GameClock.Paused || !string.IsNullOrEmpty(NetworkGameBridge.LoadStatusText);
        if (block) MaskCamera(); else RestoreCameraMask();
    }

    private void MaskCamera()
    {
        var cam = Camera.main;
        if (cam == null) return;
        if (_maskedCam == cam) { cam.eventMask = 0; return; }
        RestoreCameraMask();
        _maskedCam = cam;
        _savedMask = cam.eventMask;
        cam.eventMask = 0;
    }

    private void RestoreCameraMask()
    {
        if (_maskedCam != null) _maskedCam.eventMask = _savedMask;
        _maskedCam = null;
    }

    // ---------------------------------------------------------------- Aviso de pausa / carga

    private void RefreshOverlay()
    {
        string text = null;
        string load = NetworkGameBridge.LoadStatusText;
        if (!string.IsNullOrEmpty(load)) text = load;
        else if (!string.IsNullOrEmpty(NetworkGameBridge.WaitingForText))
        {
            text = $"Se desconectó: <color=#ffd25e>{NetworkGameBridge.WaitingForText}</color>\nEsperando a que vuelva...";
            if (NetworkGameBridge.IsLocalHost)
                text += "\n<size=60%><color=#bbbbbb>Al volver a entrar, todos siguen desde el último guardado.\nSi no puede volver: ESC → Salir al menú, y después Jugar → Cargar partida.</color></size>";
        }
        else if (NetworkGameBridge.HostPaused)
        {
            text = "PARTIDA EN PAUSA";
            text += NetworkGameBridge.IsLocalHost ? $"\n<size=60%><color=#bbbbbb>{KeyBindings.KeyName(KeyBindings.Get(KeyBindings.Action.Pause))} para reanudar</color></size>" : "\n<size=60%><color=#bbbbbb>El host la reanudará</color></size>";
        }
        bool show = text != null;
        if (_blocker.gameObject.activeSelf != show) _blocker.gameObject.SetActive(show);
        if (show && _blockerText.text != text) _blockerText.text = text;

        string seats = !string.IsNullOrEmpty(load) ? NetworkGameBridge.LoadSeatsText : "";
        if (seats != _shownSeats)
        {
            _shownSeats = seats;
            BuildSeatCards(seats);
            // con cartas, el título va arriba; sin ellas, centrado
            bool cards = !string.IsNullOrEmpty(seats);
            _blockerText.rectTransform.anchorMin = new Vector2(0.1f, cards ? 0.66f : 0.3f);
            _blockerText.rectTransform.anchorMax = new Vector2(0.9f, cards ? 0.9f : 0.7f);
        }
    }

    private void BuildSeatCards(string seats)
    {
        for (int i = _seatRow.childCount - 1; i >= 0; i--) Destroy(_seatRow.GetChild(i).gameObject);
        if (string.IsNullOrEmpty(seats)) return;
        var entries = seats.Split(';');
        var charUI = CharacterSelectionUI.Instance != null ? CharacterSelectionUI.Instance : FindFirstObjectByType<CharacterSelectionUI>(FindObjectsInactive.Include);
        const float cardW = 330f, cardH = 462f, gap = 80f, nameH = 52f, stateH = 60f;
        float totalW = entries.Length * cardW + (entries.Length - 1) * gap;
        for (int i = 0; i < entries.Length; i++)
        {
            var parts = entries[i].Split('|');
            if (parts.Length < 3) continue;
            int.TryParse(parts[1], out var ch);
            int.TryParse(parts[2], out var state);
            float x = -totalW * 0.5f + cardW * 0.5f + i * (cardW + gap);

            var slot = NewRect("Seat" + i, _seatRow);
            slot.anchorMin = slot.anchorMax = new Vector2(0.5f, 0.5f);
            slot.sizeDelta = new Vector2(cardW, nameH + cardH + stateH);
            slot.anchoredPosition = new Vector2(x, 0f);

            var card = NewRect("Card", slot, typeof(CanvasRenderer), typeof(Image));
            card.anchorMin = card.anchorMax = new Vector2(0.5f, 1f);
            card.pivot = new Vector2(0.5f, 1f);
            card.sizeDelta = new Vector2(cardW, cardH);
            card.anchoredPosition = new Vector2(0f, -nameH); // nombre arriba, estado abajo
            var img = card.GetComponent<Image>();
            img.preserveAspect = true;
            img.raycastTarget = false;
            var so = charUI != null ? charUI.ResolveCharacterSO((CharacterType)ch) : null;
            if (so != null && so.characterCardFront != null) img.sprite = so.characterCardFront;
            else img.color = new Color(0.25f, 0.25f, 0.25f);
            if (state == 0) img.color = new Color(img.color.r * 0.45f, img.color.g * 0.45f, img.color.b * 0.45f); // falta: apagada

            var nameText = NewText(slot, parts[0], 36f);
            nameText.rectTransform.anchorMin = nameText.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            nameText.rectTransform.sizeDelta = new Vector2(cardW + gap, nameH);
            nameText.rectTransform.anchoredPosition = new Vector2(0f, -nameH * 0.5f);

            string label = state == 2 ? "Listo" : state == 1 ? "Conectando..." : "Falta";
            var st = NewText(slot, label, state == 1 ? 28f : 34f);
            st.color = state == 2 ? new Color(0.45f, 1f, 0.45f) : state == 1 ? Color.white : new Color(1f, 0.35f, 0.35f);
            st.rectTransform.anchorMin = st.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            st.rectTransform.sizeDelta = new Vector2(cardW + gap, stateH);
            st.rectTransform.anchoredPosition = new Vector2(0f, stateH * 0.5f);
            if (state == 1) st.DOFade(0.35f, 0.6f).SetLoops(-1, LoopType.Yoyo).SetUpdate(true).SetLink(st.gameObject);
        }
    }

    private void RefreshHostButtons()
    {
        bool host = NetworkGameBridge.IsLocalHost;
        if (_saveBtn.activeSelf != host) _saveBtn.SetActive(host);
        if (_pauseBtn.activeSelf != host) _pauseBtn.SetActive(host);
        if (_saveStatus.gameObject.activeSelf != host) _saveStatus.gameObject.SetActive(host);
        if (!host) return;
        bool canSave = NetworkGameBridge.CanSaveNow();
        if (canSave != _lastCanSave) // solo al cambiar (si no, se pisaba el color del hover)
        {
            _lastCanSave = canSave;
            var hover = _saveBtn.GetComponent<MenuOptionHover>();
            if (hover != null) { hover.ResetVisual(); hover.enabled = canSave; }
            _saveLabel.color = canSave ? Color.white : new Color(0.5f, 0.5f, 0.5f);
        }
        if (Time.unscaledTime > _saveStatusUntil) _saveStatus.text = ""; // sin texto: el botón bloqueado ya lo indica
        _pauseLabel.text = NetworkGameBridge.HostPaused ? "Reanudar partida" : "Pausar partida";
    }

    // ---------------------------------------------------------------- Acciones

    private void Open()
    {
        if (_menu == null) return;
        _menu.gameObject.SetActive(true);
        Show(_main);
        var cg = _menu.GetComponent<CanvasGroup>();
        if (cg == null) cg = _menu.gameObject.AddComponent<CanvasGroup>();
        cg.DOKill(); cg.alpha = 0f; cg.DOFade(1f, 0.15f).SetUpdate(true);
        _saveStatusUntil = 0f;
        _lastCanSave = null;
        RefreshHostButtons();
    }

    private void Close()
    {
        if (_menu == null) return;
        _menu.gameObject.SetActive(false);
    }

    private void Show(RectTransform which)
    {
        _main.gameObject.SetActive(which == _main);
        _options.gameObject.SetActive(which == _options);
        _controls.gameObject.SetActive(which == _controls);
        _confirm.gameObject.SetActive(which == _confirm);
        if (_panel != null) _panel.sizeDelta = new Vector2(which == _options || which == _controls ? 940f : 720f, 760f);
        foreach (var h in _menu.GetComponentsInChildren<MenuOptionHover>(true)) h.ResetVisual();
        if (which == _options) _fullscreenLabel.text = FullscreenText(Screen.fullScreen);
    }

    private void OnSave()
    {
        NetworkGameBridge.TrySaveNow(out var msg);
        _saveStatus.text = msg ?? "";
        _saveStatusUntil = Time.unscaledTime + 2.5f;
    }

    private void OpenConfirm()
    {
        bool networked = NetworkGameBridge.Instance != null && NetworkGameBridge.Instance.IsSpawned;
        if (NetworkGameBridge.IsLocalHost && NetworkGameBridge.HasUnsavedChanges())
            _confirmText.text = "Al salir se perderá el progreso no guardado.\n<size=75%><color=#bbbbbb>Todos los jugadores volverán al menú.</color></size>\n¿Salir de todos modos?";
        else if (NetworkGameBridge.IsLocalHost && networked)
            _confirmText.text = "¿Seguro que quieres salir?\n<size=75%><color=#bbbbbb>Todos los jugadores volverán al menú.</color></size>";
        else
            _confirmText.text = "¿Seguro que quieres salir?";
        Show(_confirm);
    }

    private void ExitToMenu()
    {
        Close();
        var b = NetworkGameBridge.Instance;
        if (b != null && b.IsSpawned && b.IsServer) NetworkGameBridge.RequestReturnToMenu(); // el host cierra la sala: todos al menú
        else NetworkBootstrap.LeaveGame(false); // un cliente sale solo (el host queda esperando que vuelva)
    }

    // ---------------------------------------------------------------- Helpers de UI

    private static string FullscreenText(bool on) => "Pantalla completa: " + (on ? "Sí" : "No");
    private static string VolumeText(string what, float v) => $"{what}: {Mathf.RoundToInt(v * 100f)}%";

    private TMP_Text AddOption(RectTransform parent, string label, float y, UnityEngine.Events.UnityAction onClick, float width = 420f)
    {
        var btnRt = NewRect("Option_" + label, parent, typeof(CanvasRenderer), typeof(Image), typeof(Button));
        btnRt.anchorMin = btnRt.anchorMax = new Vector2(0.5f, y);
        btnRt.sizeDelta = new Vector2(width, 72f);
        btnRt.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0f);
        var btn = btnRt.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.onClick.AddListener(() => AudioManager.Play("click", 0.8f, 0.03f));
        btn.onClick.AddListener(onClick);
        var text = NewText(btnRt, label, 48f);
        Stretch(text.rectTransform);
        var hover = btnRt.gameObject.AddComponent<MenuOptionHover>();
        hover.label = text;
        return text;
    }

    private void AddVolumeRow(RectTransform parent, string what, float y, float value, System.Action<float> set)
    {
        var label = NewText(parent, VolumeText(what, value), 42f);
        Place(label.rectTransform, y, 600f, 56f);

        var root = NewRect("Slider_" + what, parent, typeof(Slider));
        root.anchorMin = root.anchorMax = new Vector2(0.5f, y - 0.065f);
        root.sizeDelta = new Vector2(440f, 22f);
        var bg = NewRect("Background", root, typeof(CanvasRenderer), typeof(Image));
        Stretch(bg);
        bg.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.18f);
        for (int i = 0; i <= 10; i++)
        {
            var tick = NewRect("Tick" + i, root, typeof(CanvasRenderer), typeof(Image));
            tick.anchorMin = tick.anchorMax = new Vector2(i / 10f, 0.5f);
            tick.sizeDelta = new Vector2(3f, i % 5 == 0 ? 30f : 18f);
            var ti = tick.GetComponent<Image>();
            ti.color = new Color(1f, 1f, 1f, 0.45f);
            ti.raycastTarget = false;
        }
        var fillArea = NewRect("FillArea", root); Stretch(fillArea);
        var fill = NewRect("Fill", fillArea, typeof(CanvasRenderer), typeof(Image));
        fill.sizeDelta = Vector2.zero;
        var fi = fill.GetComponent<Image>();
        fi.color = new Color(1f, 0.84f, 0.2f, 0.9f);
        fi.raycastTarget = false;
        var handleArea = NewRect("HandleArea", root); Stretch(handleArea);
        var handle = NewRect("Handle", handleArea, typeof(CanvasRenderer), typeof(Image));
        handle.sizeDelta = new Vector2(22f, 22f);
        var hi = handle.GetComponent<Image>();

        var s = root.GetComponent<Slider>();
        s.fillRect = fill; s.handleRect = handle; s.targetGraphic = hi;
        s.direction = Slider.Direction.LeftToRight;
        s.minValue = 0f; s.maxValue = 10f; s.wholeNumbers = true;
        s.value = Mathf.Round(value * 10f);
        var nav = s.navigation; nav.mode = Navigation.Mode.None; s.navigation = nav;
        s.onValueChanged.AddListener(v =>
        {
            float vol = v / 10f;
            set(vol);
            label.text = VolumeText(what, vol);
            AudioManager.Play("click", 0.8f, 0f, 0.02f);
        });
    }

    private TextMeshProUGUI NewText(Transform parent, string text, float size)
    {
        var rt = NewRect("Text", parent);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (_font != null) t.font = _font;
        if (_outline != null) t.fontSharedMaterial = _outline;
        t.text = text;
        t.fontSize = size;
        t.color = Color.white;
        t.alignment = TextAlignmentOptions.Center;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.raycastTarget = false;
        return t;
    }

    private static void Place(RectTransform rt, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, y);
        rt.sizeDelta = new Vector2(w, h);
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

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }
}
