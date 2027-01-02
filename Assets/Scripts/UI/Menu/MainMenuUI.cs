using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Menú principal (escena MainMenu): fondo + logo + opciones Jugar / Opciones / Salir. Todo se construye por código.
/// Cada opción es un botón invisible (más grande que el texto); al pasar el mouse el texto se pone amarillo y hace un
/// pequeño "pulso" (crece y vuelve a su tamaño).
/// </summary>
public class MainMenuUI : MonoBehaviour
{
    [Tooltip("Escena de la partida que se carga al pulsar Jugar")]
    public string gameSceneName = "MainScene";

    private RectTransform _mainGroup, _optionsGroup, _playGroup, _hostGroup, _joinGroup, _ipGroup, _loadGroup, _current;

    // Lista de salas LAN (pantalla Unirse)
    private const int MaxRoomRows = 4;
    private readonly RoomRow[] _roomRows = new RoomRow[MaxRoomRows];
    private TMP_Text _roomsStatus;
    private float _roomsRefresh;

    private class RoomRow
    {
        public RectTransform rt;
        public Image bg;
        public TMP_Text name, players, state;
        public MenuRowHover hover;
        public LanDiscovery.Room room;
    }
    private int _players = 4;
    private TMP_InputField _addressInput;
    private CanvasGroup _fade;
    private TMP_FontAsset _font;
    private Material _outline;
    private bool _leaving;
    private RectTransform _controlsGroup;
    private TMP_Text _fsLabel;
    private float _fsLabelHoldUntil;
    private ResolutionCombo _resCombo;

    // ---- Saltar la intro de la calavera con cualquier tecla o clic ----
    private const string IntroId = "MainMenuIntro", IntroSfxId = "MainMenuIntroSfx";
    private bool _introRunning;
    private float _introStartedAt;
    private AudioSource _introRattle;

    /// <summary>Lleva la intro a su estado final al instante: se completan sus animaciones (con sus callbacks: la música empieza,
    /// las mitades de la calavera se destruyen, se habilitan los clics) y se cancelan los sonidos pendientes.</summary>
    private void SkipIntro()
    {
        _introRunning = false;
        DOTween.Kill(IntroSfxId);
        if (_introRattle != null) { AudioManager.StopHandle(_introRattle, 0.1f); _introRattle = null; }
        DOTween.Complete(IntroId, true);
        if (_fade != null && !_leaving) _fade.blocksRaycasts = false;
    }

    /// <summary>Al volver de una partida con "Jugar otra vez" (cliente): abrir directo la lista de salas.</summary>
    public static bool OpenJoinOnStart;

    private void Awake()
    {
        NetworkBootstrap.CleanupGameSession(); // por si se llega desde una partida (el GameManager sobrevive entre escenas)
        Time.timeScale = 1f; // por si se vuelve al menú desde una partida terminada (la victoria congela el tiempo)
        _font = Resources.Load<TMP_FontAsset>("Fonts/boi SDF");
        _outline = Resources.Load<Material>("Fonts/boi SDF Outline");
        EnsureEventSystem();
        Build();
    }

    private static void EnsureEventSystem()
    {
        if (FindAnyObjectByType<EventSystem>() != null) return;
        new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    // ---------------- Construcción ----------------

    private void Build()
    {
        var canvasGO = new GameObject("MenuCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        var root = (RectTransform)canvasGO.transform;

        // Fondo negro detrás de todo (bordes si la pantalla no es 16:9) + imagen de fondo cubriendo la pantalla
        var black = NewRect("Black", root, typeof(CanvasRenderer), typeof(Image));
        Stretch(black);
        black.GetComponent<Image>().color = Color.black;

        // Dibujos de los laterales cayendo lentamente (detrás de las calaveras, encima del negro)
        _doodles = BuildDoodles(root);

        var bg = NewRect("Background", root, typeof(CanvasRenderer), typeof(Image), typeof(AspectRatioFitter));
        bg.anchorMin = bg.anchorMax = new Vector2(0.5f, 0.5f);
        var bgImg = bg.GetComponent<Image>();
        // Con dibujos detrás se usa la versión del fondo con el negro transparente (si no, el negro los taparía)
        Sprite bgSprite = _doodles != null ? LoadSprite("Backgrounds/menuBGAlpha") : null;
        bgImg.sprite = bgSprite != null ? bgSprite : Resources.Load<Sprite>("Backgrounds/menuBG");
        bgImg.raycastTarget = false;
        var fitter = bg.GetComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        fitter.aspectRatio = bgImg.sprite != null ? bgImg.sprite.rect.width / bgImg.sprite.rect.height : 16f / 9f;

        // Intro: la calavera entera (menuBGClosed) en el centro; se parte en dos mitades que se abren hacia los lados
        // menuBGClosedHD: misma calavera ya a la escala del fondo (armada con las mitades del fondo en alta resolución)
        var closedSprite = LoadSprite("Backgrounds/menuBGClosedHD");
        s_skullScale = 1f;
        if (closedSprite == null) { closedSprite = LoadSprite("Backgrounds/menuBGClosed"); s_skullScale = SkullScale; }
        RectTransform leftHalf = null, rightHalf = null;
        if (closedSprite != null)
        {
            leftHalf = NewSkullHalf(bg, closedSprite, true);
            rightHalf = NewSkullHalf(bg, closedSprite, false);
            bgImg.color = new Color(1f, 1f, 1f, 0f); // el fondo abierto aparece cuando las mitades llegan a su lugar
        }

        // Logo arriba, al centro
        var logo = NewRect("Logo", root, typeof(CanvasRenderer), typeof(Image));
        logo.anchorMin = logo.anchorMax = new Vector2(0.5f, 0.79f);
        logo.sizeDelta = new Vector2(682f, 389f) * 0.95f;
        var logoImg = logo.GetComponent<Image>();
        logoImg.sprite = Resources.Load<Sprite>("Backgrounds/menuLogo");
        logoImg.preserveAspect = true;
        logoImg.raycastTarget = false;

        // Opciones principales
        _mainGroup = NewRect("Main", root);
        Stretch(_mainGroup);
        AddOption(_mainGroup, "Jugar", 0.50f, () => SwitchTo(_playGroup));
        AddOption(_mainGroup, "Opciones", 0.415f, () => SwitchTo(_optionsGroup));
        AddOption(_mainGroup, "Salir", 0.33f, OnQuit);
        _current = _mainGroup;

        // Jugar → Hostear sala / Unirse a sala
        _playGroup = NewScreen(root, "JUGAR");
        // Nombre del jugador (lo verán los demás en la partida)
        var nameLabel = NewText(_playGroup, "Tu nombre", 30f);
        nameLabel.rectTransform.anchorMin = nameLabel.rectTransform.anchorMax = new Vector2(0.5f, 0.475f);
        nameLabel.rectTransform.sizeDelta = new Vector2(600f, 40f);
        nameLabel.color = new Color(0.7f, 0.7f, 0.7f);
        _nameInput = NewInput(_playGroup, new Vector2(0.5f, 0.43f), NetworkBootstrap.PlayerName);
        _nameInput.characterLimit = NetworkBootstrap.MaxNameLength;
        _nameInput.textComponent.alignment = TextAlignmentOptions.Center;
        _nameInput.onEndEdit.AddListener(v => SaveName());
        AddOption(_playGroup, "Hostear sala", 0.36f, () => { SaveName(); SwitchTo(_hostGroup); }, 480f);
        AddOption(_playGroup, "Cargar partida", 0.295f, () => { SaveName(); SwitchTo(_loadGroup); }, 520f);
        AddOption(_playGroup, "Unirse a sala", 0.23f, () => { SaveName(); SwitchTo(_joinGroup); }, 480f);
        AddOption(_playGroup, "Volver", 0.165f, () => { SaveName(); SwitchTo(_mainGroup); });

        // Cargar partida → lista de guardados (el host la abre y espera a que entren todos los de esa partida)
        _loadGroup = NewScreen(root, "CARGAR PARTIDA");
        BuildSaveTable(_loadGroup);
        AddOption(_loadGroup, "Volver", 0.08f, () => SwitchTo(_playGroup));

        // Hostear → configuración de la sala (por ahora: cantidad de jugadores)
        _hostGroup = NewScreen(root, "CONFIGURAR SALA");
        TMP_Text playersLabel = null;
        playersLabel = AddOption(_hostGroup, PlayersText(), 0.45f, () =>
        {
            _players = _players >= 4 ? 2 : _players + 1; // 2 → 3 → 4 → 2
            if (playersLabel != null) playersLabel.text = PlayersText();
        }, 560f);
        TMP_Text turnLabel = null;
        turnLabel = AddOption(_hostGroup, TurnText(), 0.38f, () =>
        {
            int cur = NetworkBootstrap.TurnMinutes;
            NetworkBootstrap.TurnMinutes = cur >= NetworkBootstrap.MaxTurnMinutes ? NetworkBootstrap.MinTurnMinutes : cur + 1; // 1 → 10 → 1
            if (turnLabel != null) turnLabel.text = TurnText();
        }, 640f);
        AddOption(_hostGroup, "Crear sala", 0.305f, OnCreateRoom, 420f);
        AddOption(_hostGroup, "Volver", 0.23f, () => SwitchTo(_playGroup));

        // Unirse → dirección del host
        _joinGroup = NewScreen(root, "UNIRSE A SALA");
        BuildRoomTable(_joinGroup);
        AddOption(_joinGroup, "Unirse por IP", 0.155f, () => SwitchTo(_ipGroup), 460f);
        AddOption(_joinGroup, "Volver", 0.08f, () => SwitchTo(_playGroup));

        // Unirse por IP (por si la búsqueda no encuentra la sala: firewall, otra subred...)
        _ipGroup = NewScreen(root, "UNIRSE POR IP");
        var hint = NewText(_ipGroup, "Dirección IP del host", 34f);
        hint.rectTransform.anchorMin = hint.rectTransform.anchorMax = new Vector2(0.5f, 0.47f);
        hint.rectTransform.sizeDelta = new Vector2(800f, 50f);
        hint.color = new Color(0.7f, 0.7f, 0.7f);
        _addressInput = NewInput(_ipGroup, new Vector2(0.5f, 0.41f), NetworkBootstrap.DefaultAddress);
        AddOption(_ipGroup, "Unirse", 0.32f, OnJoinRoom);
        AddOption(_ipGroup, "Volver", 0.235f, () => SwitchTo(_joinGroup));

        // Panel de opciones (mismo estilo)
        _optionsGroup = NewScreen(root, "OPCIONES");
        _fsLabel = AddOption(_optionsGroup, FullscreenText(), 0.47f, () =>
        {
            bool on = !Screen.fullScreen;
            ScreenSettings.SetFullscreen(on); // ventana: con la resolución elegida (no del tamaño del monitor)
            // el cambio se aplica al terminar el frame: se muestra el valor que va a quedar
            _fsLabel.text = FullscreenText(on);
            _fsLabelHoldUntil = Time.unscaledTime + 0.4f;
            DOVirtual.DelayedCall(0.15f, () => { if (_resCombo != null) _resCombo.Refresh(); }).SetUpdate(true);
        }, 700f);
        // Resolución: "Resolución:" + combo box desplegable solo con el valor
        _resCombo = ResolutionCombo.Create(_optionsGroup, new Vector2(0.5f, 0.405f), new Vector2(380f, 70f), _font, _outline, 46f, 54f);
        // Volumen: barra de 0% a 100% en pasos de 10% (cada paso suena "click")
        AddVolumeRow(_optionsGroup, "Música", 0.34f, AudioManager.MusicVolume, AudioManager.SetMusicVolume);
        AddVolumeRow(_optionsGroup, "Efectos", 0.25f, AudioManager.SfxVolume, AudioManager.SetSfxVolume);
        AddOption(_optionsGroup, "Controles", 0.15f, () => SwitchTo(_controlsGroup));
        AddOption(_optionsGroup, "Volver", 0.075f, () => SwitchTo(_mainGroup));

        // Controles: tabla Acción — Tecla (clic en una fila → "Presione una tecla para asignar")
        _controlsGroup = NewScreen(root, "CONTROLES");
        var controls = ControlsTable.Create(_controlsGroup, new Vector2(0.5f, 0.18f), new Vector2(0.5f, 0.48f), 860f, _font, _outline, 36f);
        AddOption(_controlsGroup, "Restablecer", 0.135f, () => controls.ResetDefaults(), 460f);
        AddOption(_controlsGroup, "Volver", 0.065f, () => SwitchTo(_optionsGroup));

        // Fundido desde negro + entrada del logo y las opciones
        var fadeRt = NewRect("Fade", root, typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        Stretch(fadeRt);
        fadeRt.GetComponent<Image>().color = Color.black;
        _fade = fadeRt.GetComponent<CanvasGroup>();
        _fade.alpha = 1f;
        _fade.blocksRaycasts = false;
        _fade.DOFade(0f, 0.8f).SetId(IntroId).SetUpdate(true);

        // Si hay intro de la calavera, el logo y las opciones esperan a que se abra
        float d = 0f;
        if (leftHalf != null)
        {
            d = OpenSkullIntro(leftHalf, rightHalf, bgImg);
            d = Mathf.Max(d, _introSoundsEnd); // el título sale cuando terminó el golpe de las cadenas (ballandchain)
            _fade.blocksRaycasts = true; // nada clickeable hasta que termine
            DOVirtual.DelayedCall(d + 0.6f, () => { if (!_leaving) _fade.blocksRaycasts = false; _introRunning = false; }).SetId(IntroId).SetUpdate(true);
            _introRunning = true; // tecla o clic: se salta (ver SkipIntro)
            _introStartedAt = Time.unscaledTime;
        }

        var logoImgFade = logo.GetComponent<Image>();
        logoImgFade.color = new Color(1f, 1f, 1f, 0f);
        logoImgFade.DOFade(1f, 0.45f).SetDelay(d + 0.15f).SetId(IntroId).SetUpdate(true);
        DOVirtual.DelayedCall(d + 0.15f, () => AudioManager.PlayMusic(AudioManager.MenuTrack, 1.5f)).SetId(IntroId).SetUpdate(true); // la música empieza con el título
        logo.localScale = Vector3.one * 0.85f;
        logo.DOScale(1f, 0.9f).SetEase(Ease.OutBack).SetDelay(d + 0.2f).SetId(IntroId).SetUpdate(true);
        logo.DOAnchorPosY(10f, 2.4f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetDelay(d + 1.1f).SetUpdate(true); // flota suave

        var mainCg = _mainGroup.gameObject.AddComponent<CanvasGroup>();
        mainCg.alpha = 0f;
        mainCg.DOFade(1f, 0.6f).SetDelay(d + 0.6f).SetId(IntroId).SetUpdate(true);

        // los dibujos aparecen cuando la calavera ya se abrió
        if (_doodles != null)
        {
            _doodles.color = new Color(1f, 1f, 1f, 0f);
            _doodles.DOFade(1f, 1.2f).SetDelay(d).SetId(IntroId).SetUpdate(true);
        }

        if (OpenJoinOnStart)
        {
            OpenJoinOnStart = false;
            DOVirtual.DelayedCall(d + 0.3f, () => SwitchTo(_joinGroup)).SetId(IntroId).SetUpdate(true);
        }

        // Versión en la esquina inferior derecha
        var ver = NewText(root, "v" + Application.version, 30f);
        ver.alignment = TextAlignmentOptions.BottomRight;
        ver.rectTransform.anchorMin = ver.rectTransform.anchorMax = new Vector2(1f, 0f);
        ver.rectTransform.pivot = new Vector2(1f, 0f);
        ver.rectTransform.sizeDelta = new Vector2(300f, 50f);
        ver.rectTransform.anchoredPosition = new Vector2(-28f, 22f);
        ver.color = new Color(1f, 1f, 1f, 0f);
        ver.DOFade(0.75f, 0.6f).SetDelay(d + 0.6f).SetId(IntroId).SetUpdate(true);

        // Aviso pendiente (p. ej. no se pudo abrir la sala): abajo, unos segundos
        if (!string.IsNullOrEmpty(Notice))
        {
            var note = NewText(root, Notice, 30f);
            Notice = null;
            note.rectTransform.anchorMin = new Vector2(0.15f, 0.02f);
            note.rectTransform.anchorMax = new Vector2(0.85f, 0.12f);
            note.rectTransform.offsetMin = note.rectTransform.offsetMax = Vector2.zero;
            note.textWrappingMode = TextWrappingModes.Normal;
            note.color = new Color(1f, 0.55f, 0.5f, 0f);
            note.DOFade(1f, 0.4f).SetDelay(d + 0.6f).SetUpdate(true);
            note.DOFade(0f, 0.8f).SetDelay(d + 8f).SetUpdate(true);
        }
    }

    /// <summary>Mensaje que se muestra la próxima vez que se abre el menú.</summary>
    public static string Notice;

    // ---- Dibujos laterales (parallax) ----
    private RawImage _doodles;
    private const float DoodleSpeed = 0.018f; // fracción de la imagen por segundo (~20 px/s a 1080p)

    /// <summary>Capa de pantalla completa con menuDoodles; su textura se repite de forma continua y se desplaza hacia abajo.</summary>
    private RawImage BuildDoodles(RectTransform root)
    {
        var tex = Resources.Load<Texture2D>("Backgrounds/menuDoodles");
        if (tex == null) return null;
        tex.wrapMode = TextureWrapMode.Repeat; // la imagen está hecha para repetirse (arriba empalma con abajo)
        var rt = NewRect("Doodles", root, typeof(CanvasRenderer), typeof(RawImage), typeof(AspectRatioFitter));
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        var fitter = rt.GetComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        fitter.aspectRatio = (float)tex.width / tex.height;
        var img = rt.GetComponent<RawImage>();
        img.texture = tex;
        img.raycastTarget = false;
        img.uvRect = new Rect(0f, 0f, 1f, 1f);
        return img;
    }

    private void LateUpdate()
    {
        if (_doodles == null) return;
        var r = _doodles.uvRect;
        r.y = Mathf.Repeat(r.y + DoodleSpeed * Time.unscaledDeltaTime, 1f); // y crece → la imagen baja
        _doodles.uvRect = r;
    }

    // ---- Intro de la calavera ----
    // Medidas en píxeles del fondo abierto (1920x1080): tamaño con el que se dibuja la calavera entera, su centro vertical y
    // cuánto se desplaza cada mitad para quedar sobre las medias calaveras del fondo. Ajustar si no calzan exacto.
    private const float BgW = 1920f, BgH = 1080f;
    // Valores medidos comparando ambas imágenes (coincidencia de las astas en el fondo abierto)
    private const float SkullScale = 1.705f;         // menuBGClosed (500x456) → tamaño en el fondo
    private static float s_skullScale = SkullScale;
    private const float SkullCenterFromTop = 560f;
    private const float LeftTravel = 514.9f;         // la mitad izquierda termina centrada en x≈445
    private const float RightTravel = 524.6f;        // la derecha en x≈1484.6 (el fondo no es simétrico)

    /// <summary>Una mitad de la calavera: máscara del ancho de media calavera con la imagen completa dentro, desplazada.</summary>
    private static RectTransform NewSkullHalf(RectTransform bg, Sprite sprite, bool left)
    {
        float w = sprite.rect.width * s_skullScale / BgW, h = sprite.rect.height * s_skullScale / BgH;
        float cy = 1f - SkullCenterFromTop / BgH;
        var mask = NewRect(left ? "SkullLeft" : "SkullRight", bg, typeof(RectMask2D));
        mask.anchorMin = new Vector2(left ? 0.5f - w * 0.5f : 0.5f, cy - h * 0.5f);
        mask.anchorMax = new Vector2(left ? 0.5f : 0.5f + w * 0.5f, cy + h * 0.5f);
        mask.pivot = new Vector2(left ? 1f : 0f, 0.5f); // escala desde el corte del centro: las mitades siguen unidas
        mask.offsetMin = mask.offsetMax = Vector2.zero;
        var img = NewRect("Img", mask, typeof(CanvasRenderer), typeof(Image));
        img.anchorMin = new Vector2(left ? 0f : -1f, 0f);
        img.anchorMax = new Vector2(left ? 2f : 1f, 1f);
        img.offsetMin = img.offsetMax = Vector2.zero;
        var i = img.GetComponent<Image>();
        i.sprite = sprite;
        i.raycastTarget = false;
        return mask;
    }

    /// <summary>Calavera entera → tiembla → se parte y las mitades se deslizan a los lados → aparece el fondo abierto.
    /// Devuelve cuándo termina (segundos).</summary>
    private float _introSoundsEnd;

    private float OpenSkullIntro(RectTransform left, RectTransform right, Image openBg)
    {
        // flotar 2s → tensarse (se juntan un poco y tiemblan, como una cuerda tirante) → se abren de golpe con rebote →
        // temblor del impacto → aparece el fondo abierto
        const float hold = 2.6f, tension = 0.45f, snap = 0.42f, impact = 0.4f;
        float openAt = hold + tension, settledAt = openAt + snap, endAt = settledAt + impact;
        float lTravel = LeftTravel / BgW, rTravel = RightTravel / BgW;
        var both = new[] { left, right };

        // flota suave (sube, baja y vuelve exacto a su lugar) con una leve respiración de tamaño
        foreach (var h in both)
        {
            h.DOAnchorPosY(14f, 0.5f).SetEase(Ease.InOutSine).SetLoops(4, LoopType.Yoyo).SetDelay(hold - 2f).SetId(IntroId).SetUpdate(true)
                .OnComplete(() => { if (h != null) h.anchoredPosition = Vector2.zero; });
            h.DOScale(1.025f, 1f).SetEase(Ease.InOutSine).SetLoops(2, LoopType.Yoyo).SetDelay(hold - 2f).SetId(IntroId).SetUpdate(true)
                .OnComplete(() => { if (h != null) h.localScale = Vector3.one; });
            // vibración que crece mientras se tensa
            h.DOShakeAnchorPos(tension, new Vector2(4f, 2f), 40, 90f, false, false).SetDelay(hold).SetId(IntroId).SetUpdate(true)
                .OnComplete(() => { if (h != null) h.anchoredPosition = Vector2.zero; });
        }

        // apertura (desplazando las anclas, así escala con el fondo): k<0 = se aprietan una contra otra al tensarse
        Vector2 lMin = left.anchorMin, lMax = left.anchorMax, rMin = right.anchorMin, rMax = right.anchorMax;
        System.Action<float> apply = k =>
        {
            if (left == null || right == null) return;
            float lx = lTravel * k, rx = rTravel * k;
            left.anchorMin = lMin - new Vector2(lx, 0f); left.anchorMax = lMax - new Vector2(lx, 0f);
            right.anchorMin = rMin + new Vector2(rx, 0f); right.anchorMax = rMax + new Vector2(rx, 0f);
        };
        // Sonidos: cadenas que traquetean mientras tiembla (se corta al soltarse), se rompen al abrirse y golpean al llegar a su sitio
        DOVirtual.DelayedCall(hold, () => _introRattle = AudioManager.PlayHandle("chains_rattle")).SetId(IntroSfxId).SetUpdate(true);
        DOVirtual.DelayedCall(openAt, () => { AudioManager.StopHandle(_introRattle, 0.1f); _introRattle = null; AudioManager.Play("chains_break", 1f, 0f, 0f); }).SetId(IntroSfxId).SetUpdate(true);
        DOVirtual.DelayedCall(settledAt, () => AudioManager.Play("ballandchainhit3", 1f, 0f, 0f)).SetId(IntroSfxId).SetUpdate(true);
        _introSoundsEnd = settledAt + AudioManager.ClipLength("ballandchainhit3") - 0.1f;

        var openSeq = DOTween.Sequence().SetId(IntroId).SetUpdate(true).SetDelay(hold);
        openSeq.Append(DOVirtual.Float(0f, -0.025f, tension, v => apply(v)).SetEase(Ease.InQuad));         // se tensa
        openSeq.Append(DOVirtual.Float(-0.025f, 1f, snap, v => apply(v)).SetEase(Ease.OutBack, 1.9f));    // se suelta de golpe
        openSeq.OnComplete(() => apply(1f));

        // impacto: temblor fuerte que se apaga (el fondo también tiembla y arrastra a las mitades, que son sus hijas)
        foreach (var h in both)
            h.DOShakeAnchorPos(impact, new Vector2(16f, 10f), 30, 90f, false, true).SetDelay(settledAt).SetId(IntroId).SetUpdate(true)
                .OnComplete(() => { if (h != null) h.anchoredPosition = Vector2.zero; });
        var bgRt = openBg.rectTransform;
        bgRt.DOShakeAnchorPos(impact, new Vector2(10f, 7f), 30, 90f, false, true).SetDelay(settledAt).SetId(IntroId).SetUpdate(true)
            .OnComplete(() => { if (bgRt != null) bgRt.anchoredPosition = Vector2.zero; });

        // el fondo abierto aparece cuando terminó el temblor y las mitades se desvanecen encima
        openBg.DOFade(1f, 0.3f).SetDelay(endAt).SetId(IntroId).SetUpdate(true);
        foreach (var h in both)
        {
            var img = h.GetComponentInChildren<Image>();
            img.DOFade(0f, 0.3f).SetDelay(endAt).SetId(IntroId).SetUpdate(true)
                .OnComplete(() => { if (h != null) Destroy(h.gameObject); });
        }
        return endAt;
    }

    /// <summary>Carga un sprite de Resources; si la imagen no está importada como Sprite, lo crea desde la textura.</summary>
    private static Sprite LoadSprite(string path)
    {
        var sp = Resources.Load<Sprite>(path);
        if (sp != null) return sp;
        var tex = Resources.Load<Texture2D>(path);
        return tex != null ? Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f) : null;
    }

    private string PlayersText() => $"Jugadores: < {_players} >";

    /// <summary>Pantalla secundaria (oculta al empezar) con su título arriba de las opciones.</summary>
    private RectTransform NewScreen(RectTransform root, string title)
    {
        var g = NewRect("Screen_" + title, root);
        Stretch(g);
        var t = NewText(g, title, 64f);
        t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0.5f, 0.53f);
        t.rectTransform.sizeDelta = new Vector2(1000f, 90f);
        t.color = new Color(0.85f, 0.85f, 0.85f);
        g.gameObject.SetActive(false);
        return g;
    }

    /// <summary>Campo de texto (IP) con el mismo estilo: caja oscura con borde claro.</summary>
    private TMP_InputField NewInput(RectTransform parent, Vector2 anchor, string value)
    {
        var box = NewRect("Input", parent, typeof(CanvasRenderer), typeof(Image));
        box.gameObject.SetActive(false); // el InputField se agrega ya configurado (su OnEnable necesita el texto y el viewport)
        box.anchorMin = box.anchorMax = anchor;
        box.sizeDelta = new Vector2(460f, 70f);
        box.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.12f);
        var area = NewRect("TextArea", box, typeof(RectMask2D));
        Stretch(area);
        area.offsetMin = new Vector2(16f, 6f); area.offsetMax = new Vector2(-16f, -6f);
        var text = NewText(area, "", 40f);
        Stretch(text.rectTransform);
        var input = box.gameObject.AddComponent<TMP_InputField>();
        input.textViewport = area;
        input.textComponent = text;
        input.fontAsset = _font;
        input.pointSize = 40f;
        input.characterLimit = 64;
        input.contentType = TMP_InputField.ContentType.Standard;
        input.caretColor = Color.white;
        input.customCaretColor = true;
        input.selectionColor = new Color(1f, 0.84f, 0.2f, 0.35f);
        input.text = value;
        box.gameObject.SetActive(true);
        return input;
    }

    private TMP_InputField _nameInput;

    private static string TurnText() => $"Turno: {NetworkBootstrap.TurnMinutes} min";

    /// <summary>Guarda el nombre escrito (vacío → vuelve al nombre por defecto).</summary>
    private void SaveName()
    {
        if (_nameInput == null) return;
        var n = NetworkGameBridge.CleanName(_nameInput.text);
        NetworkBootstrap.PlayerName = n;
        if (string.IsNullOrEmpty(n)) _nameInput.text = NetworkBootstrap.PlayerName;
    }

    private void OnCreateRoom()
    {
        if (_leaving) return;
        NetworkBootstrap.RequestHost(_players);
        LoadGame();
    }

    private void OnJoinRoom()
    {
        if (_leaving) return;
        NetworkBootstrap.RequestJoin(_addressInput != null ? _addressInput.text : NetworkBootstrap.DefaultAddress);
        LoadGame();
    }

    private static string VolumeText(string what, float v) => $"{what}: {Mathf.RoundToInt(v * 100f)}%";

    /// <summary>Fila de volumen: texto "Música: 60%" y debajo una barra con 11 marcas (0..100%, de 10 en 10).</summary>
    private void AddVolumeRow(RectTransform parent, string what, float y, float value, System.Action<float> set)
    {
        var label = NewText(parent, VolumeText(what, value), 46f);
        label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(0.5f, y);
        label.rectTransform.sizeDelta = new Vector2(600f, 60f);

        var root = NewRect("Slider_" + what, parent, typeof(Slider));
        root.anchorMin = root.anchorMax = new Vector2(0.5f, y - 0.045f);
        root.sizeDelta = new Vector2(460f, 22f);
        var bg = NewRect("Background", root, typeof(CanvasRenderer), typeof(Image));
        Stretch(bg);
        bg.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.18f);
        // marcas de cada 10%
        for (int i = 0; i <= 10; i++)
        {
            var tick = NewRect("Tick" + i, root, typeof(CanvasRenderer), typeof(Image));
            tick.anchorMin = tick.anchorMax = new Vector2(i / 10f, 0.5f);
            tick.sizeDelta = new Vector2(3f, i % 5 == 0 ? 30f : 18f);
            var ti = tick.GetComponent<Image>();
            ti.color = new Color(1f, 1f, 1f, 0.45f);
            ti.raycastTarget = false;
        }
        var fillArea = NewRect("FillArea", root);
        Stretch(fillArea);
        var fill = NewRect("Fill", fillArea, typeof(CanvasRenderer), typeof(Image));
        fill.sizeDelta = Vector2.zero;
        var fi = fill.GetComponent<Image>();
        fi.color = new Color(1f, 0.84f, 0.2f, 0.9f);
        fi.raycastTarget = false;
        var handleArea = NewRect("HandleArea", root);
        Stretch(handleArea);
        var handle = NewRect("Handle", handleArea, typeof(CanvasRenderer), typeof(Image));
        handle.sizeDelta = new Vector2(22f, 22f);
        var hi = handle.GetComponent<Image>();
        hi.color = Color.white;

        var s = root.GetComponent<Slider>();
        s.fillRect = fill;
        s.handleRect = handle;
        s.targetGraphic = hi;
        s.direction = Slider.Direction.LeftToRight;
        s.minValue = 0f; s.maxValue = 10f;
        s.wholeNumbers = true;
        s.value = Mathf.Round(value * 10f);
        var nav = s.navigation; nav.mode = Navigation.Mode.None; s.navigation = nav;
        s.onValueChanged.AddListener(v =>
        {
            float vol = v / 10f;
            set(vol);
            label.text = VolumeText(what, vol);
            AudioManager.Play("click", 0.8f, 0f, 0.02f); // un click por cada nodo (con el volumen de efectos nuevo)
        });
    }

    private static string FullscreenText() => FullscreenText(Screen.fullScreen);
    private static string FullscreenText(bool on) => "Pantalla completa: " + (on ? "Sí" : "No");

    /// <summary>Una opción del menú: botón invisible (zona de clic/hover amplia) con el texto centrado encima.</summary>
    private TMP_Text AddOption(RectTransform parent, string label, float y, UnityEngine.Events.UnityAction onClick, float width = 380f)
    {
        var btnRt = NewRect("Option_" + label, parent, typeof(CanvasRenderer), typeof(Image), typeof(Button));
        btnRt.anchorMin = btnRt.anchorMax = new Vector2(0.5f, y);
        btnRt.sizeDelta = new Vector2(width, 82f); // un poco más ancho que el texto (no toda la fila)
        var img = btnRt.GetComponent<Image>();
        img.color = new Color(1f, 1f, 1f, 0f); // invisible, pero recibe el mouse
        var btn = btnRt.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.onClick.AddListener(() => AudioManager.Play("click", 0.8f, 0.03f));
        btn.onClick.AddListener(onClick);

        var text = NewText(btnRt, label, 54f);
        Stretch(text.rectTransform);
        text.raycastTarget = false;

        var hover = btnRt.gameObject.AddComponent<MenuOptionHover>();
        hover.label = text;
        return text;
    }

    /// <summary>Cambia de pantalla del menú con un fundido corto.</summary>
    private void SwitchTo(RectTransform to)
    {
        if (to == null || to == _current || _leaving) return;
        var from = _current;
        _current = to;
        if (to == _joinGroup) { LanDiscovery.StartListening(); _roomsRefresh = 0f; RefreshRooms(); }
        if (to == _loadGroup) RefreshSaves();
        else if (from == _joinGroup) LanDiscovery.StopListening();
        var fromCg = GroupOf(from);
        var toCg = GroupOf(to);
        fromCg.DOKill(); toCg.DOKill();
        fromCg.blocksRaycasts = false;
        fromCg.DOFade(0f, 0.18f).SetUpdate(true).OnComplete(() =>
        {
            from.gameObject.SetActive(false);
            foreach (var h in from.GetComponentsInChildren<MenuOptionHover>(true)) h.ResetVisual();
            to.gameObject.SetActive(true);
            toCg.alpha = 0f;
            toCg.blocksRaycasts = true;
            toCg.DOFade(1f, 0.22f).SetUpdate(true);
        });
    }

    // ---------------- Salas LAN ----------------

    private void Update()
    {
        if (_introRunning && Time.unscaledTime - _introStartedAt > 0.15f && Input.anyKeyDown) SkipIntro();
        // Pantalla completa cambiada con su tecla (F11): el texto de Opciones se mantiene al día
        if (_fsLabel != null && _current == _optionsGroup && Time.unscaledTime > _fsLabelHoldUntil)
        {
            var fs = FullscreenText();
            if (_fsLabel.text != fs) { _fsLabel.text = fs; if (_resCombo != null) _resCombo.Refresh(); }
        }
        // ESC en Controles vuelve a Opciones (si no se está asignando una tecla)
        if (_current == _controlsGroup && !_leaving && Input.GetKeyDown(KeyCode.Escape) && !KeyBindings.Capturing && !ControlsTable.EscConsumedThisFrame) SwitchTo(_optionsGroup);
        if (_current != _joinGroup || _leaving) return;
        _roomsRefresh -= Time.unscaledDeltaTime;
        if (_roomsRefresh > 0f) return;
        _roomsRefresh = 0.25f;
        RefreshRooms();
    }

    private void OnDestroy()
    {
        LanDiscovery.StopListening();
    }

    /// <summary>Tabla: encabezado (Sala / Jugadores / Estado) + filas reutilizables; clic en una fila abierta = unirse.</summary>
    private void BuildRoomTable(RectTransform parent)
    {
        const float width = 1040f, rowH = 62f, headerH = 46f;
        var table = NewRect("RoomTable", parent, typeof(CanvasRenderer), typeof(Image));
        table.anchorMin = table.anchorMax = new Vector2(0.5f, 0.49f);
        table.pivot = new Vector2(0.5f, 1f);
        table.sizeDelta = new Vector2(width, headerH + rowH * MaxRoomRows + 16f);
        var tableImg = table.GetComponent<Image>();
        tableImg.color = new Color(0f, 0f, 0f, 0.55f);
        tableImg.raycastTarget = false;

        var header = NewRect("Header", table);
        header.anchorMin = new Vector2(0f, 1f); header.anchorMax = new Vector2(1f, 1f);
        header.pivot = new Vector2(0.5f, 1f);
        header.sizeDelta = new Vector2(0f, headerH);
        var grey = new Color(0.65f, 0.65f, 0.65f);
        Cell(header, "Sala", 0.03f, 0.55f, 30f, TextAlignmentOptions.Left).color = grey;
        Cell(header, "Jugadores", 0.55f, 0.77f, 30f, TextAlignmentOptions.Center).color = grey;
        Cell(header, "Estado", 0.77f, 0.97f, 30f, TextAlignmentOptions.Center).color = grey;

        for (int i = 0; i < MaxRoomRows; i++)
        {
            var row = new RoomRow();
            row.rt = NewRect("Room_" + i, table, typeof(CanvasRenderer), typeof(Image), typeof(Button));
            row.rt.anchorMin = new Vector2(0f, 1f); row.rt.anchorMax = new Vector2(1f, 1f);
            row.rt.pivot = new Vector2(0.5f, 1f);
            row.rt.offsetMin = new Vector2(8f, 0f); row.rt.offsetMax = new Vector2(-8f, 0f);
            row.rt.sizeDelta = new Vector2(-16f, rowH - 6f);
            row.rt.anchoredPosition = new Vector2(0f, -(headerH + i * rowH));
            row.bg = row.rt.GetComponent<Image>();
            row.bg.color = new Color(1f, 1f, 1f, 0.06f);
            var btn = row.rt.GetComponent<Button>();
            btn.transition = Selectable.Transition.None;
            var captured = row;
            btn.onClick.AddListener(() => OnRoomClicked(captured));
            row.name = Cell(row.rt, "", 0.02f, 0.55f, 38f, TextAlignmentOptions.Left);
            row.players = Cell(row.rt, "", 0.55f, 0.77f, 38f, TextAlignmentOptions.Center);
            row.state = Cell(row.rt, "", 0.77f, 0.98f, 34f, TextAlignmentOptions.Center);
            row.hover = row.rt.gameObject.AddComponent<MenuRowHover>();
            row.hover.bg = row.bg;
            row.hover.labels = new[] { row.name, row.players, row.state };
            row.rt.gameObject.SetActive(false);
            _roomRows[i] = row;
        }

        _roomsStatus = Cell(table, "", 0f, 1f, 34f, TextAlignmentOptions.Center);
        _roomsStatus.rectTransform.anchorMin = new Vector2(0f, 0f);
        _roomsStatus.rectTransform.anchorMax = new Vector2(1f, 1f);
        _roomsStatus.rectTransform.offsetMax = new Vector2(0f, -headerH);
        _roomsStatus.color = new Color(0.7f, 0.7f, 0.7f);
    }

    private TMP_Text Cell(RectTransform parent, string text, float x0, float x1, float size, TextAlignmentOptions align)
    {
        var t = NewText(parent, text, size);
        t.rectTransform.anchorMin = new Vector2(x0, 0f);
        t.rectTransform.anchorMax = new Vector2(x1, 1f);
        t.rectTransform.offsetMin = t.rectTransform.offsetMax = Vector2.zero;
        t.alignment = align;
        t.overflowMode = TextOverflowModes.Ellipsis;
        return t;
    }

    private void RefreshRooms()
    {
        var rooms = LanDiscovery.Poll();
        for (int i = 0; i < MaxRoomRows; i++)
        {
            var row = _roomRows[i];
            if (row == null) continue;
            var room = i < rooms.Count ? rooms[i] : null;
            row.room = room;
            bool show = room != null;
            if (row.rt.gameObject.activeSelf != show) { row.rt.gameObject.SetActive(show); if (!show) row.hover.ResetVisual(); }
            if (!show) continue;
            row.name.text = room.name;
            row.players.text = $"{room.players}/{room.maxPlayers}";
            bool can = room.CanJoin;
            row.state.text = can ? "Unirse" : (room.open ? "Llena" : "En partida");
            row.hover.interactable = can;
            if (!row.hover.Hovered) row.hover.ApplyIdle();
        }

        if (_roomsStatus != null)
        {
            if (rooms.Count > 0) _roomsStatus.text = "";
            else if (LanDiscovery.ListenError != null) _roomsStatus.text = "No se pudo buscar salas en la red.\nUsá \"Unirse por IP\".";
            else _roomsStatus.text = "Buscando salas en tu red" + new string('.', 1 + (int)(Time.unscaledTime * 2f) % 3);
        }
    }

    // ---------------- Partidas guardadas ----------------

    private const int MaxSaveRows = 5;
    private class SaveRow { public RectTransform rt; public Image bg; public TMP_Text date, who, souls; public MenuRowHover hover; public SaveInfo info; public GameObject del; }
    private readonly SaveRow[] _saveRows = new SaveRow[MaxSaveRows];
    private TMP_Text _savesStatus;

    private void BuildSaveTable(RectTransform parent)
    {
        const float width = 900f, rowH = 52f, headerH = 40f;
        var table = NewRect("SaveTable", parent, typeof(CanvasRenderer), typeof(Image));
        table.anchorMin = table.anchorMax = new Vector2(0.5f, 0.49f);
        table.pivot = new Vector2(0.5f, 1f);
        table.sizeDelta = new Vector2(width, headerH + rowH * MaxSaveRows + 16f);
        var tableImg = table.GetComponent<Image>();
        tableImg.color = new Color(0f, 0f, 0f, 0.55f);
        tableImg.raycastTarget = false;

        var header = NewRect("Header", table);
        header.anchorMin = new Vector2(0f, 1f); header.anchorMax = new Vector2(1f, 1f);
        header.pivot = new Vector2(0.5f, 1f);
        header.sizeDelta = new Vector2(0f, headerH);
        var grey = new Color(0.65f, 0.65f, 0.65f);
        Cell(header, "Guardado", 0.02f, 0.36f, 24f, TextAlignmentOptions.Left).color = grey;
        Cell(header, "Personaje", 0.36f, 0.76f, 24f, TextAlignmentOptions.Center).color = grey;
        Cell(header, "Almas", 0.76f, 0.91f, 24f, TextAlignmentOptions.Center).color = grey;

        for (int i = 0; i < MaxSaveRows; i++)
        {
            var row = new SaveRow();
            row.rt = NewRect("Save_" + i, table, typeof(CanvasRenderer), typeof(Image), typeof(Button));
            row.rt.anchorMin = new Vector2(0f, 1f); row.rt.anchorMax = new Vector2(1f, 1f);
            row.rt.pivot = new Vector2(0.5f, 1f);
            row.rt.offsetMin = new Vector2(8f, 0f); row.rt.offsetMax = new Vector2(-8f, 0f);
            row.rt.sizeDelta = new Vector2(-16f, rowH - 6f);
            row.rt.anchoredPosition = new Vector2(0f, -(headerH + i * rowH));
            row.bg = row.rt.GetComponent<Image>();
            row.bg.color = new Color(1f, 1f, 1f, 0.06f);
            var btn = row.rt.GetComponent<Button>();
            btn.transition = Selectable.Transition.None;
            var captured = row;
            btn.onClick.AddListener(() => OnSaveClicked(captured));
            row.date = Cell(row.rt, "", 0.015f, 0.36f, 26f, TextAlignmentOptions.Left);
            row.who = Cell(row.rt, "", 0.36f, 0.76f, 24f, TextAlignmentOptions.Center);
            row.souls = Cell(row.rt, "", 0.76f, 0.91f, 24f, TextAlignmentOptions.Center);
            row.hover = row.rt.gameObject.AddComponent<MenuRowHover>();
            row.hover.bg = row.bg;
            row.hover.labels = new[] { row.date, row.who, row.souls };

            // Borrar (con confirmación: un segundo clic)
            var del = NewRect("Delete", row.rt, typeof(CanvasRenderer), typeof(Image), typeof(Button));
            del.anchorMin = new Vector2(0.93f, 0.1f); del.anchorMax = new Vector2(0.995f, 0.9f);
            del.offsetMin = del.offsetMax = Vector2.zero;
            del.GetComponent<Image>().color = new Color(0.6f, 0.1f, 0.1f, 0.5f);
            var delText = NewText(del, "X", 28f);
            Stretch(delText.rectTransform);
            var delBtn = del.GetComponent<Button>();
            delBtn.transition = Selectable.Transition.None;
            delBtn.onClick.AddListener(() => OnSaveDelete(captured, delText));
            row.del = del.gameObject;
            row.rt.gameObject.SetActive(false);
            _saveRows[i] = row;
        }

        _savesStatus = Cell(table, "", 0f, 1f, 28f, TextAlignmentOptions.Center);
        _savesStatus.rectTransform.anchorMin = new Vector2(0f, 0f);
        _savesStatus.rectTransform.anchorMax = new Vector2(1f, 1f);
        _savesStatus.rectTransform.offsetMax = new Vector2(0f, -headerH);
        _savesStatus.color = new Color(0.7f, 0.7f, 0.7f);
    }

    /// <summary>Nombre legible del personaje: "TheForgotten" → "The Forgotten".</summary>
    private static string CharName(int ch) => (CharacterType)ch == CharacterType.BumBo ? "Bum-Bo" : (CharacterType)ch == CharacterType.JacobAndEsau ? "Jacob & Esau" : (CharacterType)ch == CharacterType.WhoreOfBabylon ? "Whore of Babylon"
        : System.Text.RegularExpressions.Regex.Replace(((CharacterType)ch).ToString(), "(?<=[a-z])(?=[A-Z])", " ");

    private static string SaveTitle(SaveInfo s) => s.writeTime.ToString("dd-MM-yyyy HH:mm");

    private void RefreshSaves()
    {
        var saves = SaveFiles.List();
        for (int i = 0; i < MaxSaveRows; i++)
        {
            var row = _saveRows[i];
            if (row == null) continue;
            var s = i < saves.Count ? saves[i] : null;
            row.info = s;
            row.rt.gameObject.SetActive(s != null);
            row.hover.ResetVisual();
            if (s == null) continue;
            row.date.text = SaveTitle(s);
            // El personaje (y las almas) del jugador de esta PC; si esta PC no estaba en la partida, los de todos
            var mine = s.snap.players.Find(p => p != null && !string.IsNullOrEmpty(p.machineId) && p.machineId == SaveFiles.MachineId);
            if (mine != null)
            {
                row.who.text = CharName(mine.character);
                row.souls.text = mine.souls.ToString();
            }
            else
            {
                var chars = new System.Collections.Generic.List<string>();
                var souls = new System.Collections.Generic.List<string>();
                foreach (var p in s.snap.players) { chars.Add(CharName(p.character)); souls.Add(p.souls.ToString()); }
                row.who.text = string.Join(", ", chars);
                row.souls.text = string.Join(" / ", souls);
            }
            var delText = row.del.GetComponentInChildren<TMP_Text>();
            if (delText != null) delText.text = "X";
        }
        if (_savesStatus != null) _savesStatus.text = saves.Count == 0 ? "No hay partidas guardadas." : "";
    }

    private void OnSaveClicked(SaveRow row)
    {
        if (_leaving || row == null || row.info == null) return;
        if (!NetworkBootstrap.RequestHostLoad(row.info.path)) { RefreshSaves(); return; }
        LoadGame();
    }

    private void OnSaveDelete(SaveRow row, TMP_Text label)
    {
        if (_leaving || row == null || row.info == null) return;
        if (label.text != "¿?") { label.text = "¿?"; return; } // primer clic: pide confirmar
        SaveFiles.Delete(row.info.path);
        RefreshSaves();
    }

    private void OnRoomClicked(RoomRow row)
    {
        if (_leaving || row == null || row.room == null || !row.room.CanJoin) return;
        LanDiscovery.StopListening();
        NetworkBootstrap.RequestJoin(row.room.address, row.room.port);
        LoadGame();
    }

    private static CanvasGroup GroupOf(RectTransform rt)
    {
        var cg = rt.GetComponent<CanvasGroup>();
        return cg != null ? cg : rt.gameObject.AddComponent<CanvasGroup>();
    }

    private void LoadGame()
    {
        if (_leaving) return;
        _leaving = true;
        _fade.blocksRaycasts = true;
        AudioManager.StopMusic(0.5f); // la música del menú se apaga con el fundido a negro; la del tablero entra sola al cargar
        _fade.DOFade(1f, 0.55f).SetUpdate(true).OnComplete(() => SceneManager.LoadScene(gameSceneName));
    }

    private void OnQuit()
    {
        if (_leaving) return;
        _leaving = true;
        _fade.blocksRaycasts = true;
        _fade.DOFade(1f, 0.4f).SetUpdate(true).OnComplete(() =>
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        });
    }

    // ---------------- Helpers ----------------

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

/// <summary>Hover de una opción del menú: el texto se pone amarillo y hace un pulso (crece y vuelve a su tamaño).</summary>
public class MenuOptionHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    public TMP_Text label;
    private static readonly Color Normal = Color.white;
    private static readonly Color Hover = new Color(1f, 0.84f, 0.2f);
    private static float s_lastHoverY = float.NaN;

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (label == null) return;
        // Sonido al pasar por una opción: "option_up" si está más arriba que la anterior, "option_down" si está más abajo
        float y = transform.position.y;
        AudioManager.Play(!float.IsNaN(s_lastHoverY) && y > s_lastHoverY ? "option_up" : "option_down", 0.9f, 0.02f, 0.03f);
        s_lastHoverY = y;
        Tint(Hover, 0.12f);
        var t = label.rectTransform;
        t.DOKill(true);
        t.localScale = Vector3.one;
        t.DOPunchScale(Vector3.one * 0.18f, 0.35f, 4, 0.5f).SetUpdate(true); // crece y vuelve a su tamaño
    }

    public void OnPointerExit(PointerEventData eventData) => Tint(Normal, 0.15f);

    public void OnPointerClick(PointerEventData eventData)
    {
        if (label == null) return;
        var t = label.rectTransform;
        t.DOKill(true);
        t.localScale = Vector3.one;
        t.DOPunchScale(Vector3.one * -0.1f, 0.2f, 2, 0.5f).SetUpdate(true);
    }

    public void ResetVisual()
    {
        if (label == null) return;
        DOTween.Kill(this);
        label.rectTransform.DOKill(true);
        label.rectTransform.localScale = Vector3.one;
        label.color = Normal;
    }

    private void Tint(Color target, float duration)
    {
        DOTween.Kill(this);
        Color start = label.color;
        DOTween.To(() => 0f, k => { if (label != null) label.color = Color.Lerp(start, target, k); }, 1f, duration)
            .SetUpdate(true).SetTarget(this);
    }
}

/// <summary>Hover de una fila de la tabla de salas: fondo más claro y textos en amarillo (solo si se puede unir).</summary>
public class MenuRowHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public Image bg;
    public TMP_Text[] labels;
    public bool interactable = true;
    public bool Hovered { get; private set; }

    private static readonly Color Normal = Color.white;
    private static readonly Color Disabled = new Color(0.5f, 0.5f, 0.5f);
    private static readonly Color Hover = new Color(1f, 0.84f, 0.2f);

    public void OnPointerEnter(PointerEventData eventData)
    {
        Hovered = true;
        if (!interactable) return;
        if (bg != null) bg.color = new Color(1f, 1f, 1f, 0.16f);
        if (labels != null) foreach (var l in labels) if (l != null) l.color = Hover;
        transform.DOKill(true);
        transform.localScale = Vector3.one;
        transform.DOPunchScale(Vector3.one * 0.03f, 0.3f, 4, 0.5f).SetUpdate(true);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        Hovered = false;
        ApplyIdle();
    }

    public void ApplyIdle()
    {
        if (bg != null) bg.color = new Color(1f, 1f, 1f, 0.06f);
        if (labels != null) foreach (var l in labels) if (l != null) l.color = interactable ? Normal : Disabled;
    }

    public void ResetVisual()
    {
        Hovered = false;
        transform.DOKill(true);
        transform.localScale = Vector3.one;
        ApplyIdle();
    }
}
