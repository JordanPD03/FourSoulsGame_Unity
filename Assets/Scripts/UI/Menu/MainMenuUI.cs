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

    private RectTransform _mainGroup, _optionsGroup, _playGroup, _hostGroup, _joinGroup, _current;
    private int _players = 4;
    private TMP_InputField _addressInput;
    private CanvasGroup _fade;
    private TMP_FontAsset _font;
    private Material _outline;
    private bool _leaving;

    private void Awake()
    {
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

        var bg = NewRect("Background", root, typeof(CanvasRenderer), typeof(Image), typeof(AspectRatioFitter));
        bg.anchorMin = bg.anchorMax = new Vector2(0.5f, 0.5f);
        var bgImg = bg.GetComponent<Image>();
        bgImg.sprite = Resources.Load<Sprite>("Backgrounds/menuBG");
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
        AddOption(_playGroup, "Hostear sala", 0.43f, () => SwitchTo(_hostGroup), 480f);
        AddOption(_playGroup, "Unirse a sala", 0.345f, () => SwitchTo(_joinGroup), 480f);
        AddOption(_playGroup, "Volver", 0.26f, () => SwitchTo(_mainGroup));

        // Hostear → configuración de la sala (por ahora: cantidad de jugadores)
        _hostGroup = NewScreen(root, "CONFIGURAR SALA");
        TMP_Text playersLabel = null;
        playersLabel = AddOption(_hostGroup, PlayersText(), 0.43f, () =>
        {
            _players = _players >= 4 ? 2 : _players + 1; // 2 → 3 → 4 → 2
            if (playersLabel != null) playersLabel.text = PlayersText();
        }, 560f);
        AddOption(_hostGroup, "Crear sala", 0.345f, OnCreateRoom, 420f);
        AddOption(_hostGroup, "Volver", 0.26f, () => SwitchTo(_playGroup));

        // Unirse → dirección del host
        _joinGroup = NewScreen(root, "UNIRSE A SALA");
        var hint = NewText(_joinGroup, "Dirección IP del host", 34f);
        hint.rectTransform.anchorMin = hint.rectTransform.anchorMax = new Vector2(0.5f, 0.47f);
        hint.rectTransform.sizeDelta = new Vector2(800f, 50f);
        hint.color = new Color(0.7f, 0.7f, 0.7f);
        _addressInput = NewInput(_joinGroup, new Vector2(0.5f, 0.41f), NetworkBootstrap.DefaultAddress);
        AddOption(_joinGroup, "Unirse", 0.32f, OnJoinRoom);
        AddOption(_joinGroup, "Volver", 0.235f, () => SwitchTo(_playGroup));

        // Panel de opciones (mismo estilo)
        _optionsGroup = NewScreen(root, "OPCIONES");
        TMP_Text fullscreenLabel = null;
        fullscreenLabel = AddOption(_optionsGroup, FullscreenText(), 0.43f, () =>
        {
            Screen.fullScreen = !Screen.fullScreen;
            // el cambio se aplica al terminar el frame: se muestra el valor que va a quedar
            if (fullscreenLabel != null) fullscreenLabel.text = FullscreenText(!Screen.fullScreen);
        });
        AddOption(_optionsGroup, "Volver", 0.33f, () => SwitchTo(_mainGroup));

        // Fundido desde negro + entrada del logo y las opciones
        var fadeRt = NewRect("Fade", root, typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        Stretch(fadeRt);
        fadeRt.GetComponent<Image>().color = Color.black;
        _fade = fadeRt.GetComponent<CanvasGroup>();
        _fade.alpha = 1f;
        _fade.blocksRaycasts = false;
        _fade.DOFade(0f, 0.8f).SetUpdate(true);

        // Si hay intro de la calavera, el logo y las opciones esperan a que se abra
        float d = 0f;
        if (leftHalf != null)
        {
            d = OpenSkullIntro(leftHalf, rightHalf, bgImg);
            _fade.blocksRaycasts = true; // nada clickeable hasta que termine
            DOVirtual.DelayedCall(d + 0.6f, () => { if (!_leaving) _fade.blocksRaycasts = false; }).SetUpdate(true);
        }

        var logoImgFade = logo.GetComponent<Image>();
        logoImgFade.color = new Color(1f, 1f, 1f, 0f);
        logoImgFade.DOFade(1f, 0.45f).SetDelay(d + 0.15f).SetUpdate(true);
        logo.localScale = Vector3.one * 0.85f;
        logo.DOScale(1f, 0.9f).SetEase(Ease.OutBack).SetDelay(d + 0.2f).SetUpdate(true);
        logo.DOAnchorPosY(10f, 2.4f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetDelay(d + 1.1f).SetUpdate(true); // flota suave

        var mainCg = _mainGroup.gameObject.AddComponent<CanvasGroup>();
        mainCg.alpha = 0f;
        mainCg.DOFade(1f, 0.6f).SetDelay(d + 0.6f).SetUpdate(true);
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
    private float OpenSkullIntro(RectTransform left, RectTransform right, Image openBg)
    {
        const float hold = 2.6f, open = 1.0f; // ~0.6s de fundido desde negro + 2s flotando
        float lTravel = LeftTravel / BgW, rTravel = RightTravel / BgW;
        var both = new[] { left, right };

        // flota suave (sube, baja y vuelve exacto a su lugar antes de abrirse) con una leve respiración de tamaño
        foreach (var h in both)
        {
            h.DOAnchorPosY(14f, 0.5f).SetEase(Ease.InOutSine).SetLoops(4, LoopType.Yoyo).SetDelay(hold - 2f).SetUpdate(true)
                .OnComplete(() => { if (h != null) h.anchoredPosition = Vector2.zero; });
            h.DOScale(1.025f, 1f).SetEase(Ease.InOutSine).SetLoops(2, LoopType.Yoyo).SetDelay(hold - 2f).SetUpdate(true)
                .OnComplete(() => { if (h != null) h.localScale = Vector3.one; });
        }

        // se abren (desplazando las anclas, así escala con el fondo)
        Vector2 lMin = left.anchorMin, lMax = left.anchorMax, rMin = right.anchorMin, rMax = right.anchorMax;
        DOVirtual.Float(0f, 1f, open, k =>
        {
            float lx = lTravel * k, rx = rTravel * k;
            left.anchorMin = lMin - new Vector2(lx, 0f); left.anchorMax = lMax - new Vector2(lx, 0f);
            right.anchorMin = rMin + new Vector2(rx, 0f); right.anchorMax = rMax + new Vector2(rx, 0f);
        }).SetEase(Ease.InOutCubic).SetDelay(hold).SetUpdate(true);

        // el fondo abierto aparece al final y las mitades se desvanecen encima
        openBg.DOFade(1f, 0.35f).SetDelay(hold + open).SetUpdate(true);
        foreach (var h in both)
        {
            var img = h.GetComponentInChildren<Image>();
            img.DOFade(0f, 0.35f).SetDelay(hold + open).SetUpdate(true)
                .OnComplete(() => { if (h != null) Destroy(h.gameObject); });
        }
        return hold + open;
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
        _fade.DOFade(1f, 0.5f).SetUpdate(true).OnComplete(() => SceneManager.LoadScene(gameSceneName));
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

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (label == null) return;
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
