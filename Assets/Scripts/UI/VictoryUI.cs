using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Pantalla de victoria: cuando un jugador gana (OnPlayerWon) se congela la partida, se oscurece todo y aparece "¡GANASTE!"
/// (o "¡X GANÓ!" para los demás) con la carta de personaje del ganador, su nombre y confeti cayendo.
/// Se crea sola al cargar la escena; usa su propio canvas por encima de todo (incluida la mano).
/// </summary>
public class VictoryUI : MonoBehaviour
{
    public static VictoryUI Instance { get; private set; }

    private bool _subscribed, _shown;
    private GameManager _subscribedGm; // el GameManager al que estamos suscritos (cambia en cada partida nueva)
    private TMP_Text _votesLabel;
    private static int s_votes, s_votesTotal;
    private RectTransform _root, _confettiLayer;

    private class Confetto { public RectTransform rt; public Vector2 vel; public float spin, sway, phase; }
    private readonly List<Confetto> _confetti = new List<Confetto>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null) return;
        var go = new GameObject("VictoryUI");
        go.AddComponent<VictoryUI>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_subscribed && GameManager.Instance != null) GameManager.Instance.OnPlayerWon -= HandleWon;
        if (_shown) Time.timeScale = 1f;
    }

    /// <summary>Al salir de la partida: quita la pantalla y vuelve a esperar al GameManager de la próxima partida.</summary>
    public void ResetForNewGame()
    {
        if (_subscribedGm != null) _subscribedGm.OnPlayerWon -= HandleWon;
        _subscribedGm = null;
        _subscribed = false;
        _shown = false;
        _confetti.Clear();
        _votesLabel = null;
        s_votes = s_votesTotal = 0;
        _root = null; _confettiLayer = null;
        for (int i = transform.childCount - 1; i >= 0; i--) Destroy(transform.GetChild(i).gameObject);
        Time.timeScale = 1f;
    }

    private void Update()
    {
        // Suscribirse al GameManager ACTUAL. Al empezar otra partida el anterior se destruye al final del frame: si nos
        // suscribíamos a él justo antes, nunca escuchábamos la victoria de la partida nueva.
        var gm = GameManager.Instance;
        if (gm != null && gm != _subscribedGm)
        {
            if (_subscribedGm != null) _subscribedGm.OnPlayerWon -= HandleWon;
            gm.OnPlayerWon += HandleWon;
            _subscribedGm = gm;
            _subscribed = true;
        }
        if (_shown) UpdateConfetti(Time.unscaledDeltaTime);
    }

    private void HandleWon(PlayerData winner)
    {
        if (_shown || winner == null) return;
        _shown = true;
        GameManager.Instance?.SetGameOver();
        // Lo que quedó pendiente al ganar (Brimstone al matar a Mom's Heart, "¿Pasar de habitación?") ya no importa: se cierra
        if (RoomChangePromptUI.Instance != null) RoomChangePromptUI.Instance.Hide();
        if (CardDecisionPromptUI.Instance != null) CardDecisionPromptUI.Instance.Hide();
        PlayerBoardPicker.CancelIfActive();
        MonsterBoardPicker.CancelIfActive();
        ItemBoardPicker.CancelIfActive();
        ShopMultiPicker.CancelIfActive();
        if (CardPreviewUI.Instance != null && CardPreviewUI.Instance.IsPreviewShowing) CardPreviewUI.Instance.HidePreview();
        if (RoomUI.Instance != null && RoomUI.Instance.IsPreviewOpen) RoomUI.Instance.HidePreview();
        Build(winner);
        Time.timeScale = 0f; // se detiene todo (la pantalla de victoria anima con tiempo sin escalar)
    }

    // ---------------- Construcción ----------------

    private void Build(PlayerData winner)
    {
        var canvasGO = new GameObject("VictoryCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        try { canvas.sortingLayerName = "UI"; } catch { } // misma capa que la mano, con orden mayor: queda por encima de ella
        canvas.sortingOrder = 32000;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        _root = NewRect("Root", canvasGO.transform, typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        Stretch(_root);
        var dim = _root.GetComponent<Image>();
        dim.color = new Color(0f, 0f, 0f, 0.78f); // bloquea los clics a todo lo de atrás
        var group = _root.GetComponent<CanvasGroup>();
        group.alpha = 0f;
        group.DOFade(1f, 0.5f).SetUpdate(true);

        // Resplandor detrás de la carta
        var glow = NewRect("Glow", _root, typeof(CanvasRenderer), typeof(Image));
        glow.anchorMin = glow.anchorMax = new Vector2(0.5f, 0.44f);
        glow.sizeDelta = new Vector2(820f, 820f);
        var glowImg = glow.GetComponent<Image>();
        glowImg.sprite = SoftGlowSprite();
        glowImg.color = new Color(1f, 0.82f, 0.3f, 0.75f);
        glowImg.raycastTarget = false;
        glow.DOScale(1.12f, 1.2f).SetLoops(-1, LoopType.Yoyo).SetEase(Ease.InOutSine).SetUpdate(true);

        // Carta de personaje del ganador
        var so = GameManager.Instance != null ? GameManager.Instance.GetCharacterSO(winner.character) : null;
        var cardRt = NewRect("CharacterCard", _root, typeof(CanvasRenderer), typeof(Image));
        cardRt.anchorMin = cardRt.anchorMax = new Vector2(0.5f, 0.44f);
        cardRt.sizeDelta = new Vector2(330f, 460f);
        var cardImg = cardRt.GetComponent<Image>();
        cardImg.sprite = so != null ? so.characterCardFront : null;
        cardImg.preserveAspect = true;
        cardImg.raycastTarget = false;
        if (cardImg.sprite == null) cardImg.color = new Color(1f, 1f, 1f, 0f);
        cardRt.localScale = Vector3.zero;
        cardRt.DOScale(1f, 0.6f).SetEase(Ease.OutBack).SetDelay(0.35f).SetUpdate(true);
        cardRt.localRotation = Quaternion.Euler(0f, 0f, -12f);
        cardRt.DOLocalRotate(Vector3.zero, 0.6f).SetEase(Ease.OutBack).SetDelay(0.35f).SetUpdate(true);

        // Luego flota "sobre el agua": se mece muy lento (primero ~15° a la derecha, luego a la izquierda) y a la vez
        // se agranda y achica un 10%, con ritmos distintos para que no se vea mecánico.
        // Rotación como péndulo: va a la derecha (-15°) y desde ahí oscila sin parar entre derecha e izquierda (nunca se
        // detiene en el centro). Se anima el ángulo a mano (DOVirtual) porque DOLocalRotate pasando por 0° puede tomar el camino largo.
        float startZ = 0f;
        DOVirtual.Float(0f, -15f, 2.2f, z => { if (cardRt != null) cardRt.localEulerAngles = new Vector3(0f, 0f, z); })
            .SetEase(Ease.OutSine).SetDelay(1f).SetUpdate(true).SetLink(cardRt.gameObject)
            .OnComplete(() =>
            {
                startZ = -15f;
                DOVirtual.Float(startZ, 15f, 4.4f, z => { if (cardRt != null) cardRt.localEulerAngles = new Vector3(0f, 0f, z); })
                    .SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true).SetLink(cardRt.gameObject);
            });
        cardRt.DOScale(1.1f, 3.1f).SetEase(Ease.InOutSine).SetDelay(1f).SetLoops(-1, LoopType.Yoyo).SetUpdate(true).SetLink(cardRt.gameObject);

        // Título
        var local = NetworkPrototypeHelper.LocalActingPlayer();
        bool iWon = !NetworkPrototypeHelper.IsNetworked || (local != null && local.playerId == winner.playerId);
        var title = NewText(_root, "Title", 120f, new Color(1f, 0.85f, 0.3f));
        title.rectTransform.anchorMin = title.rectTransform.anchorMax = new Vector2(0.5f, 0.9f);
        title.rectTransform.sizeDelta = new Vector2(1600f, 160f);
        title.text = iWon ? "¡GANASTE!" : "¡FIN DE LA PARTIDA!";
        title.rectTransform.localScale = Vector3.one * 2.2f;
        title.alpha = 0f;
        DOTween.To(() => title.alpha, v => title.alpha = v, 1f, 0.35f).SetDelay(0.15f).SetUpdate(true);
        title.rectTransform.DOScale(1f, 0.5f).SetEase(Ease.OutBack).SetDelay(0.15f).SetUpdate(true);
        title.rectTransform.DOScale(1.06f, 0.9f).SetLoops(-1, LoopType.Yoyo).SetEase(Ease.InOutSine).SetDelay(0.8f).SetUpdate(true);

        // Nombre del ganador
        var name = NewText(_root, "Name", 64f, Color.white);
        name.rectTransform.anchorMin = name.rectTransform.anchorMax = new Vector2(0.5f, 0.755f); // encima de la carta
        name.rectTransform.sizeDelta = new Vector2(1400f, 90f);
        name.text = iWon ? winner.playerName : $"{winner.playerName} ganó";
        name.alpha = 0f;
        DOTween.To(() => name.alpha, v => name.alpha = v, 1f, 0.4f).SetDelay(0.8f).SetUpdate(true);

        _confettiLayer = NewRect("Confetti", _root);
        Stretch(_confettiLayer);
        SpawnConfetti(160, true);
        DOVirtual.DelayedCall(1.2f, () => SpawnConfetti(90, false), true);
        DOVirtual.DelayedCall(2.6f, () => SpawnConfetti(90, false), true);

        // Botones (encima del confeti). Aparecen después de la celebración.
        var buttons = NewRect("Buttons", _root, typeof(CanvasGroup));
        Stretch(buttons);
        var bcg = buttons.GetComponent<CanvasGroup>();
        bcg.alpha = 0f;
        bcg.interactable = false;
        DOTween.To(() => bcg.alpha, v => bcg.alpha = v, 1f, 0.5f).SetDelay(2.2f).SetUpdate(true)
            .OnComplete(() => { if (bcg != null) bcg.interactable = true; });
        AddButton(buttons, "Revancha", new Vector2(0.4f, 0.07f), new Color(0.2f, 0.62f, 0.27f), NetworkGameBridge.RequestRematchVote);
        AddButton(buttons, "Volver", new Vector2(0.6f, 0.07f), new Color(0.72f, 0.18f, 0.18f), NetworkGameBridge.RequestReturnToMenu);

        // Votos para jugar otra vez (encima del botón): "1/2", "2/4"... se actualiza cuando alguien lo elige
        _votesLabel = NewText(buttons, "Votes", 44f, new Color(1f, 0.84f, 0.2f));
        _votesLabel.rectTransform.anchorMin = _votesLabel.rectTransform.anchorMax = new Vector2(0.4f, 0.14f);
        _votesLabel.rectTransform.sizeDelta = new Vector2(300f, 60f);
        RefreshVotesLabel(false);

        PanelMinimizeUtil.RegisterBlocker(_root, () => _shown);
    }

    /// <summary>Red: cantidad de jugadores que eligieron "Jugar otra vez" (llega desde el servidor).</summary>
    public static void SetRematchVotes(int count, int total)
    {
        s_votes = count;
        s_votesTotal = total;
        if (Instance != null) Instance.RefreshVotesLabel(true);
    }

    private void RefreshVotesLabel(bool punch)
    {
        if (_votesLabel == null) return;
        _votesLabel.text = s_votes > 0 && s_votesTotal > 0 ? $"{s_votes}/{s_votesTotal}" : "";
        if (punch && s_votes > 0)
        {
            var t = _votesLabel.rectTransform;
            t.DOKill(true);
            t.localScale = Vector3.one;
            t.DOPunchScale(Vector3.one * 0.35f, 0.4f, 5, 0.5f).SetUpdate(true);
        }
    }

    /// <summary>Botón de color (verde/rojo) con borde oscuro y texto blanco; al pasar el mouse se aclara y pulsa.</summary>
    private static void AddButton(RectTransform parent, string label, Vector2 anchor, Color color, UnityEngine.Events.UnityAction onClick)
    {
        var border = NewRect("Btn_" + label, parent, typeof(CanvasRenderer), typeof(Image), typeof(Button));
        border.anchorMin = border.anchorMax = anchor;
        border.sizeDelta = new Vector2(340f, 84f);
        var borderImg = border.GetComponent<Image>();
        borderImg.color = new Color(0.08f, 0.05f, 0.04f, 0.95f);

        var fill = NewRect("Fill", border, typeof(CanvasRenderer), typeof(Image));
        Stretch(fill);
        fill.offsetMin = new Vector2(5f, 5f); fill.offsetMax = new Vector2(-5f, -5f);
        var fillImg = fill.GetComponent<Image>();
        fillImg.color = color;
        fillImg.raycastTarget = false;

        // brillo superior (da volumen)
        var shine = NewRect("Shine", fill, typeof(CanvasRenderer), typeof(Image));
        shine.anchorMin = new Vector2(0f, 0.55f); shine.anchorMax = Vector2.one;
        shine.offsetMin = shine.offsetMax = Vector2.zero;
        var shineImg = shine.GetComponent<Image>();
        shineImg.color = new Color(1f, 1f, 1f, 0.12f);
        shineImg.raycastTarget = false;

        var btn = border.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        bool clicked = false;
        btn.onClick.AddListener(() =>
        {
            if (clicked) return;
            clicked = true;
            fillImg.color = Color.Lerp(color, Color.black, 0.35f); // queda "presionado"
            onClick();
        });

        var text = NewText(fill, "Text", 40f, Color.white);
        Stretch(text.rectTransform);
        text.text = label;

        var hover = border.gameObject.AddComponent<ColorButtonHover>();
        hover.fill = fillImg;
        hover.baseColor = color;
        hover.isPressed = () => clicked;
    }

    // ---------------- Confeti ----------------

    private static readonly Color[] ConfettiColors =
    {
        new Color(1f, 0.3f, 0.35f), new Color(1f, 0.82f, 0.2f), new Color(0.3f, 0.85f, 0.45f),
        new Color(0.3f, 0.6f, 1f), new Color(0.85f, 0.4f, 1f), new Color(1f, 0.55f, 0.15f), Color.white
    };

    /// <summary>burst = sale disparado desde abajo hacia arriba; si no, cae desde arriba.</summary>
    private float _rainAccum;

    private void SpawnConfetti(int count, bool burst, bool justAboveTop = false)
    {
        if (_confettiLayer == null) return;
        Vector2 size = _confettiLayer.rect.size;
        if (size.x < 10f) size = new Vector2(1920f, 1080f);
        for (int i = 0; i < count; i++)
        {
            var rt = NewRect("c", _confettiLayer, typeof(CanvasRenderer), typeof(Image));
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(Random.Range(10f, 18f), Random.Range(18f, 30f));
            var img = rt.GetComponent<Image>();
            img.color = ConfettiColors[Random.Range(0, ConfettiColors.Length)];
            img.raycastTarget = false;
            var c = new Confetto { rt = rt, spin = Random.Range(-540f, 540f), sway = Random.Range(20f, 70f), phase = Random.Range(0f, 6.28f) };
            if (burst)
            {
                bool left = i % 2 == 0;
                rt.anchoredPosition = new Vector2((left ? -0.45f : 0.45f) * size.x, -0.5f * size.y - 20f);
                c.vel = new Vector2((left ? 1f : -1f) * Random.Range(150f, 650f), Random.Range(900f, 1500f));
            }
            else
            {
                rt.anchoredPosition = new Vector2(Random.Range(-0.5f, 0.5f) * size.x, 0.5f * size.y + (justAboveTop ? Random.Range(15f, 40f) : Random.Range(20f, 400f)));
                c.vel = new Vector2(Random.Range(-60f, 60f), Random.Range(-120f, -40f));
            }
            rt.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
            _confetti.Add(c);
        }
    }

    private void UpdateConfetti(float dt)
    {
        if (_confettiLayer == null) return;
        float bottom = -0.5f * Mathf.Max(1080f, _confettiLayer.rect.height) - 60f;
        for (int i = _confetti.Count - 1; i >= 0; i--)
        {
            var c = _confetti[i];
            if (c.rt == null) { _confetti.RemoveAt(i); continue; }
            c.vel.y = Mathf.Max(c.vel.y - 900f * dt, -260f);          // gravedad con velocidad terminal (cae como papel)
            c.vel.x *= Mathf.Pow(0.35f, dt);                           // frena lo horizontal
            c.phase += dt * 3f;
            var p = c.rt.anchoredPosition + c.vel * dt;
            p.x += Mathf.Sin(c.phase) * c.sway * dt;
            c.rt.anchoredPosition = p;
            c.rt.localRotation = Quaternion.Euler(0f, 0f, c.rt.localEulerAngles.z + c.spin * dt);
            float flip = Mathf.Abs(Mathf.Cos(c.phase * 1.3f));
            c.rt.localScale = new Vector3(Mathf.Max(0.15f, flip), 1f, 1f);
            if (p.y < bottom) { Destroy(c.rt.gameObject); _confetti.RemoveAt(i); }
        }
        // lluvia continua y pareja mientras la pantalla está abierta (ritmo fijo, sin huecos)
        _rainAccum += dt * 22f;
        while (_rainAccum >= 1f && _confetti.Count < 320) { _rainAccum -= 1f; SpawnConfetti(1, false, true); }
    }

    private static Sprite s_softGlow;
    /// <summary>Resplandor circular suave en alta resolución (degradado radial, sin bordes pixelados).</summary>
    private static Sprite SoftGlowSprite()
    {
        if (s_softGlow != null) return s_softGlow;
        const int n = 256;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[n * n];
        float r = n * 0.5f;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r)) / r;
                float a = Mathf.Clamp01(1f - d);
                a = a * a * (3f - 2f * a);          // suavizado
                px[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply();
        s_softGlow = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
        return s_softGlow;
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
        t.textWrappingMode = TextWrappingModes.NoWrap;
        var outline = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (outline != null) t.fontSharedMaterial = outline;
        return t;
    }
}

/// <summary>Hover de los botones de color de la pantalla final: se aclara y hace un pulso.</summary>
public class ColorButtonHover : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler, UnityEngine.EventSystems.IPointerExitHandler
{
    public Image fill;
    public Color baseColor;
    public System.Func<bool> isPressed;

    public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData e)
    {
        if (isPressed != null && isPressed()) return;
        if (fill != null) fill.color = Color.Lerp(baseColor, Color.white, 0.22f);
        transform.DOKill(true);
        transform.localScale = Vector3.one;
        transform.DOPunchScale(Vector3.one * 0.08f, 0.3f, 4, 0.5f).SetUpdate(true);
    }

    public void OnPointerExit(UnityEngine.EventSystems.PointerEventData e)
    {
        if (isPressed != null && isPressed()) return;
        if (fill != null) fill.color = baseColor;
    }
}
