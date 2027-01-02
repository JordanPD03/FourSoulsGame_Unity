using UnityEngine;
//using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;
using DG.Tweening;

/// <summary>
/// World-space UI para mostrar la zona de un jugador sobre el tablero:
/// - Carta de personaje + ítem eterno
/// - Stats: vida, monedas, ataque (iconos + textos)
/// - Nombre del jugador
/// - Tesoros ganados durante partida (cartas físicas)
/// - Abanico de cartas bocabajo (mano)
/// </summary>
public class PlayerBoardDisplay : MonoBehaviour
{
    public enum Corner
    {
        BottomRight,
        TopLeft,
        TopRight,
        BottomLeft
    }

    [Header("Carta de Personaje e Ítem Eterno (World-Space)")]
    // Carta de personaje--
    public SpriteRenderer characterCardRenderer;
    public SpriteRenderer eternalItemRenderer;

    [Header("Nombre del Jugador (Texto 3D)")]
    public TMP_Text playerNameText3D;
    [Tooltip("Multiplicador para ajustar el offset del nombre en jugadores del lado izquierdo (aumentar si se sale de pantalla, reducir si está muy dentro)")]
    [Range(0f, 3f)]
    public float nameOffsetMultiplier = 1.5f;

    [Header("Stats (World-Space)")]
    [Tooltip("GameObject padre que contiene todos los stats (iconos y textos). Si se asigna, solo este objeto se moverá.")]
    public Transform statsContainer;
    public SpriteRenderer coinsIconRenderer;
    public TMP_Text coinsText3D;
    public TMP_Text healthText3D;
    public TMP_Text attackText3D;
    public SpriteRenderer soulsIconRenderer;
    public TMP_Text soulsText3D;

    [Header("Tesoros (instanciar durante partida)")]
    public Transform itemsContainer;
    public GameObject itemCardPrefab;
    [Tooltip("Escala aplicada a cada carta de item al instanciarla (1 = tamaño del prefab, 0.5 = mitad, etc.)")]
    public float itemCardScale = 1f;
    [Tooltip("Espaciado horizontal entre cartas de tesoro (en unidades locales del container)")]
    public float itemSpacing = 0.2f;
    [Tooltip("Hueco entre la carta de objeto eterno y el primer tesoro (unidades locales del container)")]
    public float itemsStartGap = 0.6f;
    [Tooltip("Máximo de tesoros por fila antes de envolver a la siguiente")]
    public int maxItemsPerRow = 5;
    [Tooltip("Espaciado vertical entre filas de tesoros (en unidades locales del container)")]
    public float rowSpacing = 0.12f;

    [Header("Abanico de Mano (cartas bocabajo)")]
    public Transform handFanContainer;
    public GameObject handCardPrefab; // carta bocabajo genérica
    public Vector2 handCardSize = new Vector2(1.0f, 1.4f); // world units
    public float handCardSpacing = 0.15f;
    public float handCardRotationStep = 5f; // grados entre cartas
    [Tooltip("Separación extra para TOP (positivo = más lejos del borde superior)")]
    public float handFanExtraYTop = 0.2f;
    [Tooltip("Separación extra para BOTTOM (positivo = más lejos del borde inferior)")]
    public float handFanExtraYBottom = 0.2f;

    [Header("Layout (world-space)")]
    [Tooltip("Si está activo, reposiciona elementos en X según la esquina (izquierda/derecha). Las posiciones locales del prefab determinan alturas y distancias.")]
    public bool repositionByCorner = true;

    private PlayerData boundPlayer;
    private CharacterDataSO boundCharSO;
    private readonly List<GameObject> spawnedItems = new List<GameObject>();
    private readonly List<GameObject> spawnedHandCards = new List<GameObject>();
    private Corner currentCorner = Corner.BottomRight;

    // Flag para suprimir RefreshItems durante animaciones de compra
    private bool suppressItemRefresh = false;

    // Posiciones originales del prefab para aplicar flip correctamenta
    private Vector3 originalCharacterPos;
    private Vector3 originalEternalPos;
    private Vector3 originalNamePos;
    private float nameRectWidth; // Ancho del RectTransform del nombre para calcular offset
    private Vector3 originalStatsContainerPos; // Nueva: posición del container de stats
    private Vector3 originalItemsContainerPos;
    private Vector3 originalHandFanPos;
    private bool originalPositionsCaptured = false;

    private void OnEnable()
    {
        CaptureOriginalPositions();
        Subscribe();
    }

    private void CaptureOriginalPositions()
    {
        if (originalPositionsCaptured) return;
        
        if (characterCardRenderer != null) originalCharacterPos = characterCardRenderer.transform.localPosition;
        if (eternalItemRenderer != null) originalEternalPos = eternalItemRenderer.transform.localPosition;
        if (playerNameText3D != null)
        {
            originalNamePos = playerNameText3D.transform.localPosition;
            // Capturar el ancho del RectTransform para calcular offset
            var nameRect = playerNameText3D.GetComponent<RectTransform>();
            if (nameRect != null)
            {
                nameRectWidth = nameRect.rect.width;
            }
        }
        if (statsContainer != null) originalStatsContainerPos = statsContainer.localPosition;
        if (itemsContainer != null) originalItemsContainerPos = itemsContainer.localPosition;
        if (handFanContainer != null) originalHandFanPos = handFanContainer.localPosition;
        
    originalPositionsCaptured = true;
    }

    private void OnDisable()
    {
        Unsubscribe();
        // Unregister del UIRegistry si corresponde
        if (UIRegistry.Instance != null && boundPlayer != null)
        {
            UIRegistry.Instance.UnregisterPlayerBoard(boundPlayer.playerId, this);
        }
    }

    public PlayerData BoundPlayer => boundPlayer;

    private Sequence _charFlipSeq;
    private float _charFlipBaseX;

    /// <summary>Flip (The Enigma): la carta de personaje gira (se angosta hasta desaparecer) y del otro lado aparece su nueva cara.</summary>
    public void PlayCharacterFlip(PlayerData player, CharacterDataSO to)
    {
        if (characterCardRenderer == null || !characterCardRenderer.enabled) { Bind(player, to); return; }
        var t = characterCardRenderer.transform;
        if (_charFlipSeq != null && _charFlipSeq.IsActive()) _charFlipSeq.Complete(true); // otro giro en curso: termina primero
        else _charFlipBaseX = t.localScale.x;
        float sx = _charFlipBaseX;
        _charFlipSeq = DOTween.Sequence()
            .Append(t.DOScaleX(0f, 0.2f).SetEase(Ease.InQuad))
            .AppendCallback(() => Bind(player, to))
            .Append(t.DOScaleX(sx, 0.2f).SetEase(Ease.OutQuad))
            .OnKill(() => { if (t != null) t.localScale = new Vector3(sx, t.localScale.y, t.localScale.z); });
    }

    public void Bind(PlayerData player, CharacterDataSO charSO)
    {
        if (boundPlayer != player) _itemOrder.Clear();
        boundPlayer = player;
        boundCharSO = charSO;
        _lastKnownHealthForDamageAnim = player != null ? player.health : int.MinValue;

        UpdateCharacterCard();
        if (characterCardRenderer != null) GuppysEyeIcon.Attach(this, characterCardRenderer); // Guppy's Eye: ojo para ver su mano
        UpdateEternalItem();
        UpdatePlayerName();
        UpdateStats();
        RefreshItems();
        RefreshHandFan();
        UpdateDeadStateVisual();
        ApplyHeartShieldVisual(boundPlayer != null && boundPlayer.damageShield);

        // Aplicar layout world-space tras Bind
        ApplyWorldSpaceLayout();

        // Registrar este board como destino de UI para este jugador (requiere boundPlayer)
        if (UIRegistry.Instance != null && boundPlayer != null)
        {
            UIRegistry.Instance.RegisterPlayerBoard(boundPlayer.playerId, this);
        }
    }

    private void Subscribe()
    {
        if (GameManager.Instance == null) return;
        GameManager.Instance.OnPlayerHealthChanged += HandleHealthChanged;
        GameManager.Instance.Chain.OnLinkAdded += HandleChainLinkFx;
        GameManager.Instance.OnPlayerCoinsChanged += HandleCoinsChanged;
        GameManager.Instance.OnPlayerAttackChanged += HandleAttackChanged;
        GameManager.Instance.OnSoulCollected += HandleSoulCollected;
        GameManager.Instance.OnSoulLost += HandleSoulCollected; // Judgement: también se actualiza al perder un alma
        GameManager.Instance.OnCardDrawn += HandleCardDrawn;
        GameManager.Instance.OnCardPlayed += HandleCardPlayed;
        GameManager.Instance.OnItemsChanged += HandleItemsChanged;
        GameManager.Instance.OnCardDiscarded += HandleCardDiscarded;
        GameManager.Instance.OnHandCountChanged += HandleHandCountChanged;
        GameManager.Instance.OnItemCountersChanged += HandleItemCountersChanged;
        GameManager.Instance.OnPlayerLootStateChanged += HandleLootStateChanged;
        GameManager.Instance.OnDamageShieldChanged += HandleDamageShieldChanged;
        GameManager.Instance.OnPlayerTurnChanged += HandleTurnChangedForNameColor;
        GameManager.Instance.OnPhaseChanged += HandlePhaseChangedForNameColor;
    }

    private void Unsubscribe()
    {
        if (GameManager.Instance == null) return;
        GameManager.Instance.OnPlayerHealthChanged -= HandleHealthChanged;
        GameManager.Instance.Chain.OnLinkAdded -= HandleChainLinkFx;
        GameManager.Instance.OnPlayerCoinsChanged -= HandleCoinsChanged;
        GameManager.Instance.OnPlayerAttackChanged -= HandleAttackChanged;
        GameManager.Instance.OnSoulCollected -= HandleSoulCollected;
        GameManager.Instance.OnSoulLost -= HandleSoulCollected;
        GameManager.Instance.OnCardDrawn -= HandleCardDrawn;
        GameManager.Instance.OnCardPlayed -= HandleCardPlayed;
        GameManager.Instance.OnItemsChanged -= HandleItemsChanged;
        GameManager.Instance.OnCardDiscarded -= HandleCardDiscarded;
        GameManager.Instance.OnHandCountChanged -= HandleHandCountChanged;
        GameManager.Instance.OnItemCountersChanged -= HandleItemCountersChanged;
        GameManager.Instance.OnPlayerLootStateChanged -= HandleLootStateChanged;
        GameManager.Instance.OnDamageShieldChanged -= HandleDamageShieldChanged;
        GameManager.Instance.OnPlayerTurnChanged -= HandleTurnChangedForNameColor;
        GameManager.Instance.OnPhaseChanged -= HandlePhaseChangedForNameColor;
    }

    // ---- Battle Royale: la carta de personaje de un jugador atacable se resalta (borde verde pulsante) para el jugador activo ----
    private bool _attackHighlighted;
    private float _nextAttackHighlightCheck;

    private void Update()
    {
        AnimateBoxSparkles();
        AnimateCompostMotes();
        if (Time.unscaledTime < _nextAttackHighlightCheck) return;
        _nextAttackHighlightCheck = Time.unscaledTime + 0.25f;
        UpdateAttackableHighlight();
        UpdateStatusBadges(); // también reposiciona si cambió el texto del nombre o del ataque
        UpdateGlitchLoop();
        UpdateCurseHover();
    }

    private void UpdateAttackableHighlight()
    {
        if (characterCardRenderer == null || boundPlayer == null) return;
        var gm = GameManager.Instance;
        bool want = false;
        // Durante una selección de objetivos (bomba, etc.) el TargetingManager controla el resaltado de esta carta:
        // no se toca (antes se apagaba aquí y el jugador no aparecía como objetivo) y se olvida el estado propio.
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting)
        {
            _attackHighlighted = false;
            return;
        }
        if (gm != null && gm.IsBattleRoyaleActive && NetworkPrototypeHelper.IsMyTurn()
            && gm.GetCurrentPhase() == GamePhase.Action && !gm.IsInCombatNow)
        {
            var me = gm.GetCurrentPlayer();
            want = me != null && me != boundPlayer && me.health > 0 && boundPlayer.health > 0
                   && (gm.IsPvpInProgress ? gm.PvpTargetId == boundPlayer.playerId : (NetworkPrototypeHelper.IsRemoteClient || gm.GetRemainingAttacks(me) > 0));
        }
        if (want == _attackHighlighted) return;
        _attackHighlighted = want;
        var wt = characterCardRenderer.GetComponent<WorldTargetable>();
        if (wt == null) return;
        wt.Highlight(want);
        // Highlight cancela los tweens del transform: se restaura el giro de la carta (habilidad gastada = 90°)
        characterCardRenderer.transform.localRotation = Quaternion.Euler(0f, 0f, boundPlayer.characterAbilityReady ? 0f : 90f);
    }

    private bool IsMyPlayer(PlayerData player)
    {
        return boundPlayer != null && player != null && boundPlayer.playerId == player.playerId;
    }

    // Eventos
    private int _lastKnownHealthForDamageAnim = int.MinValue;

    private void HandleHealthChanged(PlayerData player, int newHealth)
    {
        if (!IsMyPlayer(player)) return;

        // Estos paneles (uno por jugador, en las esquinas del tablero) nunca tuvieron ninguna
        // animación al recibir daño, ni siquiera en hotseat — solo actualizaban el texto. El
        // punch del icono de vida animado que sí existe (PlayerStatsUI) vive en un panel
        // separado que no se usa durante la partida en red. Se agrega acá un shake + flash
        // rojo sobre la carta de personaje (mismo criterio que MonsterSlot.PlayTakeDamageAnimation
        // para monstruos), disparado cuando la vida baja.
        bool tookDamage = _lastKnownHealthForDamageAnim != int.MinValue && newHealth < _lastKnownHealthForDamageAnim;
        _lastKnownHealthForDamageAnim = newHealth;

        // Actualizar el tinte de "muerto" ANTES del flash de daño, para que si este golpe fue
        // el que lo mató, el flash capture el gris como color al que volver (en vez de blanco).
        UpdateDeadStateVisual();
        ApplyHeartShieldVisual(boundPlayer != null && boundPlayer.damageShield);

        if (tookDamage)
        {
            PlayDamageAnimation();
        }

        UpdateStats();
    }

    // ---- Fila de indicadores junto al nombre: dorso de Loot (jugada gratuita disponible), dado verde +X (bufo a tiradas), espada roja +X (ataque temporal), corazones azules (protección) ----
    private SpriteRenderer _lootBackBadge;
    private SpriteRenderer _rollBuffDie, _atkBuffSword;
    private TextMeshPro _rollBuffText, _atkBuffText;
    private SpriteRenderer _shieldHeartA, _shieldHeartB, _preventHeart;
    private TextMeshPro _preventText;
    private SpriteRenderer _tempHpHeart, _extraTurnSun, _skipTurnBadge;
    private SpriteRenderer _counterHpHeart; private TextMeshPro _counterHpText; private string _counterHpSource; // Hypercoagulation: +1♥ por contador
    private SpriteRenderer _counterAtkSword; private TextMeshPro _counterAtkText; private string _counterAtkSource; // Abyss: +1 de daño por cada 2 contadores
    private SpriteRenderer _roomAtkSword; private TextMeshPro _roomAtkText; // Samson's Blessing / Might for the Meek: +1 de ataque de la habitación (para todos los que lo reciben)
    private SpriteRenderer _roomHpHeart; private TextMeshPro _roomHpText; // Maggy's Blessing: +1♥ mientras la habitación esté activa
    private SpriteRenderer _extraAttackSword; private TMPro.TextMeshPro _extraAttackText; // puede atacar veces adicionales: espada dorada (la de los monstruos)
    private SpriteRenderer _mustAttackBadge; private TMPro.TextMeshPro _mustAttackText; // debe atacar (Ambush, Conquest, Monster Manual): vena de enfado
    private SpriteRenderer _doubleLootBadge; private TMPro.TextMeshPro _doubleLootText; // Two of Clubs: reverso de Loot con "x2"
    private SpriteRenderer _holyBadge; // Holy Card / Holy Mantle: cruz azul (previene la próxima muerte este turno)
    private bool _holyWasOn; // para el "pop" al aparecer
    private SpriteRenderer _lemonBadge; // Lemon Mishap activo este turno
    private bool _lemonWasOn;
    private SpriteRenderer _spiderBadge; // Mutant Spider: la próxima tirada se hace con 4 dados
    private bool _spiderWasOn;
    private SpriteRenderer _siblingBadge; // Sibling Rivalry: se une al próximo ataque del jugador activo (debufo)
    private bool _siblingWasOn;
    private SpriteRenderer _turnShieldBadge; // Trinity Shield / Get Out of Jail Card: los otros no juegan Loot ni activan objetos
    private bool _turnShieldWasOn;
    private SpriteRenderer _compostBadge, _crystalBadge;          // Compost (mosca con aura verde) / Crystal Ball (bola de cristal con el número)
    private TextMeshPro _crystalText;
    private SpriteRenderer _telepathyBadge; private TextMeshPro _telepathyText; // Telepathy for Dummies (número para la próxima tirada)
    private SpriteRenderer _redCandleBadge; private TextMeshPro _redCandleText; // Red Candle (número elegido)
    private SpriteRenderer _mirrorBadge; // The Mirror: pagó ♥ este turno (+1 tesoro por cada monstruo que muera)
    private static Sprite s_mirrorIcon;
    private SpriteRenderer _boxBadge, _blankCardBadge;          // Box! (reverso de Loot dorado con destellos) / Blank Card (carta en blanco)
    private SpriteRenderer[] _boxSparkles;
    private SpriteRenderer[] _compostMotes; // Compost: partículas verdes "olorosas" que suben alrededor de la mosca
    private const int CompostMoteCount = 12;
    private static Sprite s_softDot;

    /// <summary>Punto suave (radial) para partículas.</summary>
    // ---------------------------------------------------------------- Resplandor de los bufos/debufos

    private struct GlowInfo { public Sprite sprite; public Color color; }
    private static readonly Dictionary<Sprite, GlowInfo> s_glows = new Dictionary<Sprite, GlowInfo>();

    /// <summary>
    /// Resplandor con la FORMA del icono: su silueta (alfa) engordada y difuminada, en blanco (se tiñe con el color del icono),
    /// y el color representativo del icono (promedio de sus píxeles más vivos). Se calcula una vez por sprite; no necesita Read/Write en la textura.
    /// </summary>
    private static GlowInfo IconGlow(Sprite s)
    {
        if (s == null) return default;
        if (s_glows.TryGetValue(s, out var cached)) return cached;
        var info = new GlowInfo { color = new Color(1f, 0.9f, 0.5f) };
        RenderTexture rt = null, prev = RenderTexture.active;
        try
        {
            var r = s.textureRect; var t = s.texture;
            const int Long = 64, Pad = 18;
            float aspect = r.width / Mathf.Max(1f, r.height);
            int w = aspect >= 1f ? Long : Mathf.Max(8, Mathf.RoundToInt(Long * aspect));
            int h = aspect >= 1f ? Mathf.Max(8, Mathf.RoundToInt(Long / aspect)) : Long;
            rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(t, rt, new Vector2(r.width / t.width, r.height / t.height), new Vector2(r.x / t.width, r.y / t.height));
            RenderTexture.active = rt;
            var read = new Texture2D(w, h, TextureFormat.RGBA32, false);
            read.ReadPixels(new Rect(0, 0, w, h), 0, 0); read.Apply();
            var px = read.GetPixels();
            Object.Destroy(read);

            // Color
            float wr = 0, wg = 0, wb = 0, wt = 0;
            foreach (var c in px)
            {
                if (c.a < 0.5f) continue;
                Color.RGBToHSV(c, out _, out float sat, out float val);
                float wgt = c.a * (0.05f + sat * sat) * val; // pesan los colores vivos, no los contornos negros ni el blanco
                wr += c.r * wgt; wg += c.g * wgt; wb += c.b * wgt; wt += wgt;
            }
            if (wt > 0f)
            {
                Color.RGBToHSV(new Color(wr / wt, wg / wt, wb / wt), out float hh, out float sa, out float v);
                info.color = sa < 0.15f ? new Color(1f, 0.95f, 0.75f) : Color.HSVToRGB(hh, Mathf.Max(sa, 0.75f), 1f); // gris/blanco → halo claro
            }

            // Silueta con margen, engordada y difuminada
            int W = w + Pad * 2, H = h + Pad * 2;
            var a = new float[W * H];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) a[(y + Pad) * W + x + Pad] = px[y * w + x].a;
            a = MaxPass(a, W, H, 3);
            for (int i = 0; i < 3; i++) a = BoxBlur(a, W, H, 4);
            var outPx = new Color32[W * H];
            for (int i = 0; i < a.Length; i++) outPx[i] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a[i] * 1.7f) * 255f));
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(outPx); tex.Apply();
            float ppu = w / Mathf.Max(0.0001f, s.bounds.size.x); // el icono interior mide lo mismo que el sprite original
            info.sprite = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), ppu);
        }
        catch (System.Exception) { }
        finally { RenderTexture.active = prev; if (rt != null) RenderTexture.ReleaseTemporary(rt); }
        s_glows[s] = info;
        return info;
    }

    private static float[] MaxPass(float[] a, int W, int H, int rad)
    {
        var tmp = new float[a.Length]; var o = new float[a.Length];
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { float m = 0; for (int k = -rad; k <= rad; k++) { int xx = x + k; if (xx >= 0 && xx < W) m = Mathf.Max(m, a[y * W + xx]); } tmp[y * W + x] = m; }
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { float m = 0; for (int k = -rad; k <= rad; k++) { int yy = y + k; if (yy >= 0 && yy < H) m = Mathf.Max(m, tmp[yy * W + x]); } o[y * W + x] = m; }
        return o;
    }

    private static float[] BoxBlur(float[] a, int W, int H, int rad)
    {
        var tmp = new float[a.Length]; var o = new float[a.Length]; float n = rad * 2 + 1;
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { float sum = 0; for (int k = -rad; k <= rad; k++) { int xx = Mathf.Clamp(x + k, 0, W - 1); sum += a[y * W + xx]; } tmp[y * W + x] = sum / n; }
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { float sum = 0; for (int k = -rad; k <= rad; k++) { int yy = Mathf.Clamp(y + k, 0, H - 1); sum += tmp[yy * W + x]; } o[y * W + x] = sum / n; }
        return o;
    }

    /// <summary>Pone (una vez por icono) un resplandor con la forma y el color del icono detrás del indicador, con un leve latido.</summary>
    private const float GlowMaxAlpha = 0.7f, GlowMinAlpha = 0.4f; // resplandor más suave (antes 1 → 0,65)
    private static void EnsureBadgeGlow(SpriteRenderer sr)
    {
        if (sr == null || sr.sprite == null) return;
        var info = IconGlow(sr.sprite);
        if (info.sprite == null) return;
        var t = sr.transform.Find("Glow");
        SpriteRenderer g;
        if (t == null)
        {
            var go = new GameObject("Glow");
            go.transform.SetParent(sr.transform, false);
            g = go.AddComponent<SpriteRenderer>();
            t = go.transform;
        }
        else g = t.GetComponent<SpriteRenderer>();
        if (g == null) return;
        g.sortingLayerID = sr.sortingLayerID;
        g.sortingOrder = sr.sortingOrder - 1;
        t.localPosition = new Vector3(sr.sprite.bounds.center.x, sr.sprite.bounds.center.y, 0.001f);
        t.localScale = Vector3.one;
        var c = info.color * new Color(sr.color.r, sr.color.g, sr.color.b, 1f);
        if (g.sprite != info.sprite || g.color.r != c.r || g.color.g != c.g || g.color.b != c.b || !DOTween.IsTweening(g))
        {
            g.sprite = info.sprite;
            g.DOKill();
            g.color = new Color(c.r, c.g, c.b, GlowMaxAlpha);
            g.DOFade(GlowMinAlpha, 0.9f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetLink(g.gameObject); // latido suave
        }
    }

    private static Sprite SoftDotSprite()
    {
        if (s_softDot != null) return s_softDot;
        const int N = 32;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                px[y * N + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
            }
        tex.SetPixels32(px); tex.Apply();
        s_softDot = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        return s_softDot;
    }

    /// <summary>Compost: las partículas verdes nacen alrededor de la mosca, suben ondulando y se desvanecen (cada una con su fase).</summary>
    private void AnimateCompostMotes()
    {
        if (_compostBadge == null || _compostMotes == null || !_compostBadge.gameObject.activeInHierarchy || _compostBadge.sprite == null) return;
        var sb = _compostBadge.sprite.bounds.size;
        float baseScale = sb.y * 0.16f / Mathf.Max(0.0001f, SoftDotSprite().bounds.size.y);
        for (int i = 0; i < _compostMotes.Length; i++)
        {
            var m = _compostMotes[i];
            if (m == null) continue;
            float t = Mathf.Repeat(Time.time * 0.45f + i * (1f / CompostMoteCount) + (i % 3) * 0.13f, 1f);
            float ang = i * 2.39996f; // ángulo de oro: repartidas alrededor
            float r = 0.38f + 0.08f * Mathf.Sin(i * 1.7f);
            float x = Mathf.Cos(ang) * r * sb.x + Mathf.Sin((t + i) * 6.28f) * 0.05f * sb.x;
            float y = Mathf.Sin(ang) * r * 0.75f * sb.y - 0.05f * sb.y + t * 0.45f * sb.y; // sube
            m.transform.localPosition = new Vector3(x, y, 0f);
            m.transform.localScale = Vector3.one * baseScale * (0.6f + 0.5f * Mathf.Sin(i * 3.1f) * 0.5f + 0.4f) * (1f - 0.4f * t);
            float k = Mathf.Sin(t * Mathf.PI);
            m.color = new Color(0.45f, 1f, 0.35f, 0.85f * k);
        }
    }
    private static readonly Vector2[] BoxSparklePos = { new Vector2(-0.32f, 0.36f), new Vector2(0.34f, 0.12f), new Vector2(-0.12f, -0.34f) };
    private static Sprite s_sparkle;

    /// <summary>Destello de 4 puntas (blanco, bordes suaves) generado por código.</summary>
    /// <summary>Icono pequeño de espejo (marco dorado ovalado, cristal celeste con brillo), generado en tiempo de ejecución.</summary>
    private static Sprite MirrorIconSprite()
    {
        if (s_mirrorIcon != null) return s_mirrorIcon;
        const int N = 64;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                float d = Mathf.Sqrt((u / 0.72f) * (u / 0.72f) + (v / 0.95f) * (v / 0.95f)); // óvalo vertical
                Color c = new Color(0, 0, 0, 0);
                if (d <= 0.78f)
                {
                    float t = Mathf.Clamp01((v + 1f) * 0.5f);
                    c = Color.Lerp(new Color(0.45f, 0.7f, 0.95f, 1f), new Color(0.82f, 0.95f, 1f, 1f), t); // cristal
                    float g = Mathf.Abs((u + 0.25f) - (v - 0.1f) * 0.6f); // destello diagonal
                    if (g < 0.09f && v > -0.4f && v < 0.6f) c = Color.Lerp(c, Color.white, 0.85f);
                }
                else if (d <= 1f) c = Color.Lerp(new Color(0.95f, 0.75f, 0.2f, 1f), new Color(0.6f, 0.38f, 0.08f, 1f), (d - 0.78f) / 0.22f); // marco dorado
                px[y * N + x] = c;
            }
        tex.SetPixels32(px); tex.Apply();
        s_mirrorIcon = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        return s_mirrorIcon;
    }

    private static Sprite SparkleSprite()
    {
        if (s_sparkle != null) return s_sparkle;
        const int N = 64;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = Mathf.Abs((x + 0.5f) / N * 2f - 1f), dy = Mathf.Abs((y + 0.5f) / N * 2f - 1f);
                float star = Mathf.Clamp01(1f - (Mathf.Sqrt(dx) + Mathf.Sqrt(dy)) / 1.0f); // astroide: 4 puntas finas
                float core = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy) / 0.35f);
                float a = Mathf.Clamp01(star * 2.2f + core * 0.8f);
                px[y * N + x] = new Color32(255, 255, (byte)(230 + 25 * core), (byte)(a * 255f));
            }
        tex.SetPixels32(px); tex.Apply();
        s_sparkle = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        return s_sparkle;
    }

    /// <summary>Box!: los destellos sobre el reverso dorado titilan (cada uno con su fase).</summary>
    private void AnimateBoxSparkles()
    {
        if (_boxBadge == null || _boxSparkles == null || !_boxBadge.gameObject.activeInHierarchy || _boxBadge.sprite == null) return;
        var sb = _boxBadge.sprite.bounds.size;
        float baseScale = sb.y * 0.32f / Mathf.Max(0.0001f, SparkleSprite().bounds.size.y);
        for (int i = 0; i < _boxSparkles.Length; i++)
        {
            var s = _boxSparkles[i];
            if (s == null) continue;
            float t = Mathf.Repeat(Time.time * 0.8f + i * 0.37f, 1f);
            float k = Mathf.Sin(t * Mathf.PI); // aparece y desaparece
            s.transform.localPosition = new Vector3(BoxSparklePos[i].x * sb.x, BoxSparklePos[i].y * sb.y, 0f);
            s.transform.localScale = Vector3.one * baseScale * (0.25f + 0.9f * k);
            s.transform.localRotation = Quaternion.Euler(0f, 0f, t * 45f);
            s.color = new Color(1f, 1f, 0.85f, k);
        }
    }
    private TextMeshPro _tempHpText;
    [Tooltip("Altura en mundo de los indicadores junto al nombre")]
    public float statusBadgeHeight = 0.45f;
    [Tooltip("Separación entre indicadores (mundo)")]
    public float statusBadgeGap = 0.08f;

    /// <summary>Vida máxima extra por contadores (Hypercoagulation: +1♥ por contador) y el nombre del objeto que la da.</summary>
    private static int CounterHealthBonus(PlayerData p, out string source)
    {
        source = null;
        int total = 0;
        if (p == null) return 0;
        foreach (var list in new[] { p.activeItems, p.passiveItems })
        {
            if (list == null) continue;
            foreach (var it in list)
            {
                if (it == null || it.maxHealthPerCounter <= 0 || it.counters <= 0) continue;
                total += it.maxHealthPerCounter * it.counters;
                source = source == null ? it.cardName : source + " / " + it.cardName;
            }
        }
        return total;
    }

    /// <summary>Daño extra por contadores (Abyss: +1 por cada 2 contadores) y el nombre del objeto que lo da.</summary>
    private static int CounterAttackBonus(PlayerData p, out string source)
    {
        source = null;
        int total = 0;
        if (p == null) return 0;
        foreach (var list in new[] { p.activeItems, p.passiveItems })
        {
            if (list == null) continue;
            foreach (var it in list)
            {
                if (it == null || it.silenced || it.attackPerCounters <= 0) continue;
                int n = it.counters / it.attackPerCounters;
                if (n <= 0) continue;
                total += n;
                source = source == null ? it.cardName : source + " / " + it.cardName;
            }
        }
        return total;
    }

    private static SpriteRenderer NewBadgeSprite(Transform parent, string name, Sprite sprite, Renderer like, int orderOffset)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, true);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        if (like != null) { sr.sortingLayerID = like.sortingLayerID; sr.sortingOrder = like.sortingOrder + orderOffset; }
        return sr;
    }

    private static TextMeshPro NewBadgeText(SpriteRenderer host, TMP_Text styleFrom, Renderer like, int orderOffset)
    {
        var tgo = new GameObject("Text");
        tgo.transform.SetParent(host.transform, false);
        var t = tgo.AddComponent<TextMeshPro>();
        t.alignment = TextAlignmentOptions.Center;
        t.color = Color.white;
        t.fontStyle = FontStyles.Bold;
        t.enableAutoSizing = false;
        t.fontSize = 5f;
        t.rectTransform.sizeDelta = new Vector2(3f, 3f);
        if (styleFrom != null && styleFrom.font != null) t.font = styleFrom.font;
        var mat = t.fontMaterial;
        mat.EnableKeyword(ShaderUtilities.Keyword_Outline);
        mat.SetColor(ShaderUtilities.ID_OutlineColor, Color.black);
        mat.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.4f);
        t.UpdateMeshPadding();
        var r = t.GetComponent<Renderer>();
        if (like != null) { r.sortingLayerID = like.sortingLayerID; r.sortingOrder = like.sortingOrder + orderOffset; }
        return t;
    }

    private static void FitHeight(SpriteRenderer sr, float worldHeight)
    {
        if (sr == null || sr.sprite == null) return;
        float h = sr.sprite.bounds.size.y;
        float s = h > 0f ? worldHeight / h : 1f;
        float parentScale = sr.transform.parent != null ? Mathf.Max(0.0001f, sr.transform.parent.lossyScale.y) : 1f;
        sr.transform.localScale = Vector3.one * (s / parentScale);
    }

    /// <summary>Coloca 'sr' en la fila (cursor = borde ya ocupado, dir = +1 hacia la derecha / -1 hacia la izquierda) y avanza el cursor.</summary>
    private void PlaceInRow(SpriteRenderer sr, ref float cursor, float dir, float y, float z, float height)
    {
        sr.gameObject.SetActive(true);
        FitHeight(sr, height);
        EnsureBadgeGlow(sr);
        float w = sr.sprite.bounds.size.x * sr.transform.lossyScale.x;
        sr.transform.position = new Vector3(cursor + dir * (statusBadgeGap + w * 0.5f), y, z);
        cursor += dir * (statusBadgeGap + w);
    }

    /// <summary>Muestra/oculta los indicadores. Todos van en la misma fila, al lado del nombre y hacia el interior de la pantalla.</summary>
    /// <summary>+N al dado de la próxima tirada de ataque que ofrecen los objetos aún sin gastar (Bum-Bo! nivel 1+).</summary>
    private static int AvailableRollDiceBonus(PlayerData p, System.Collections.Generic.List<string> parts = null)
    {
        int total = 0;
        foreach (var list in new[] { p.passiveItems, p.activeItems })
        {
            if (list == null) continue;
            foreach (var item in list)
            {
                if (item == null) continue;
                if (item.attackRollBonusIfBroke > 0 && p.coins == 0) { total += item.attackRollBonusIfBroke; parts?.Add($"{item.cardName}: +{item.attackRollBonusIfBroke} a tus tiradas de ataque (con 0¢)"); } // Empty Vessel
                if (item.attackRollBonus > 0) { total += item.attackRollBonus; parts?.Add($"{item.cardName}: +{item.attackRollBonus} a tus tiradas de ataque"); } // Meat!
                if (item.triggerSpent || item.passiveTriggers == null) continue;
                foreach (var t in item.passiveTriggers)
                {
                    if (t == null || !GameManager.IsInstantRollBuff(t) || (t.minCounters > 0 && item.counters < t.minCounters)) continue;
                    int d = 0;
                    foreach (var e in t.effects) if (e is AddToRollEffect a) d += a.delta;
                    total += d;
                    if (d != 0) parts?.Add($"{item.cardName}: {(d > 0 ? "+" : "")}{d} a tu primera tirada {(t.trigger == TriggerEvent.OnAttackRoll ? "de ataque " : "de dado ")}del turno");
                }
            }
        }
        return total;
    }

    /// <summary>+ataque para la próxima tirada de ataque que ofrecen los objetos aún sin gastar (Curved Horn).</summary>
    /// <summary>Texto "Curved Horn: +1, Polydactyly: +1" de los objetos que aún dan + a la primera tirada de ataque.</summary>
    private static string RollAttackBonusSources(PlayerData p)
    {
        var parts = new System.Collections.Generic.List<string>();
        foreach (var list in new[] { p.passiveItems, p.activeItems })
        {
            if (list == null) continue;
            foreach (var item in list)
            {
                if (item == null || item.triggerSpent || item.passiveTriggers == null) continue;
                int n = 0;
                foreach (var t in item.passiveTriggers)
                {
                    if (t == null || t.trigger != TriggerEvent.OnAttackRoll || t.effects == null) continue;
                    foreach (var e in t.effects) if (e is AddAttackForRollEffect a) n += a.amount;
                }
                if (n != 0) parts.Add($"{item.cardName}: {(n > 0 ? "+" : "")}{n}");
            }
        }
        return string.Join(", ", parts);
    }

    private static int AvailableRollAttackBonus(PlayerData p)
    {
        int total = 0;
        foreach (var list in new[] { p.passiveItems, p.activeItems })
        {
            if (list == null) continue;
            foreach (var item in list)
            {
                if (item == null || item.triggerSpent || item.passiveTriggers == null) continue;
                foreach (var t in item.passiveTriggers)
                {
                    if (t == null || t.trigger != TriggerEvent.OnAttackRoll || t.effects == null) continue;
                    foreach (var e in t.effects) if (e is AddAttackForRollEffect a) total += a.amount;
                }
            }
        }
        return total;
    }

    private void UpdateStatusBadges()
    {
        var gm = GameManager.Instance;
        if (boundPlayer == null || gm == null || playerNameText3D == null) return;
        var nameR = playerNameText3D.GetComponent<Renderer>();
        if (nameR == null) return;

        var current = gm.GetCurrentPlayer();
        bool isTurn = current != null && current.playerId == boundPlayer.playerId;
        bool showLoot = isTurn && boundPlayer.hasChosenCharacter && boundPlayer.health > 0 && gm.GetCurrentPhase() != GamePhase.End
            && boundPlayer.lootPlaysRemaining + boundPlayer.bonusLootPlays > 0; // Library Card: jugadas extra de tu turno
        int rollBonus = boundPlayer.tempRollBonus;
        var rollParts = new System.Collections.Generic.List<string>();
        int tempRoll = rollBonus; // lo que ya había antes de sumar los objetos (The Empress, etc.: hasta el final del turno)
        int firstRollDice = isTurn ? AvailableRollDiceBonus(boundPlayer, rollParts) : 0; // Bum-Bo! disponible: su +2 se ve hasta que se gaste
        rollBonus += firstRollDice;
        int nextAtkMod = boundPlayer.nextAttackRollMod; // Parabite / Round Worm / Polycephalus
        rollBonus += nextAtkMod;
        int atkBonus = boundPlayer.tempAttackBonus;
        if (isTurn) atkBonus += AvailableRollAttackBonus(boundPlayer); // Curved Horn disponible: se muestra su +1 hasta que se gaste
        bool shield = boundPlayer.damageShield;
        int prevent = boundPlayer.damagePrevention + boundPlayer.damageInstanceCap; // Dagaz (puntos) + Guppy's Paw (instancia de hasta N)
        bool holyOn = boundPlayer.holyCardShield; // Holy Card
        bool braOn = boundPlayer.damageReduceTo1; // Mom's Bra
        var curses = CurseCards(boundPlayer);
        _curseCards = curses;
        _hoverEntries.Clear();

        if (_curseSkull != null) _curseSkull.gameObject.SetActive(false);
        if (_lootBackBadge != null) _lootBackBadge.gameObject.SetActive(false);
        if (_rollBuffDie != null) _rollBuffDie.gameObject.SetActive(false);
        if (_atkBuffSword != null) _atkBuffSword.gameObject.SetActive(false);
        if (_shieldHeartA != null) { _shieldHeartA.gameObject.SetActive(false); _shieldHeartB.gameObject.SetActive(false); }
        if (_preventHeart != null) _preventHeart.gameObject.SetActive(false);
        if (_tempHpHeart != null) _tempHpHeart.gameObject.SetActive(false);
        if (_roomHpHeart != null) _roomHpHeart.gameObject.SetActive(false);
        if (_counterHpHeart != null) _counterHpHeart.gameObject.SetActive(false);
        if (_counterAtkSword != null) _counterAtkSword.gameObject.SetActive(false);
        if (_roomAtkSword != null) _roomAtkSword.gameObject.SetActive(false);
        if (_extraTurnSun != null) _extraTurnSun.gameObject.SetActive(false);
        if (_skipTurnBadge != null) _skipTurnBadge.gameObject.SetActive(false);
        int skipN = boundPlayer.skipTurns;
        if (_boxBadge != null) _boxBadge.gameObject.SetActive(false);
        if (_mirrorBadge != null) _mirrorBadge.gameObject.SetActive(false);
        bool mirrorOn = gm != null && gm.MirrorBadgeActive(boundPlayer);
        if (_blankCardBadge != null) _blankCardBadge.gameObject.SetActive(false);
        if (_compostBadge != null) _compostBadge.gameObject.SetActive(false);
        if (_crystalBadge != null) _crystalBadge.gameObject.SetActive(false);
        if (_holyBadge != null) _holyBadge.gameObject.SetActive(false);
        if (_lemonBadge != null) _lemonBadge.gameObject.SetActive(false);
        bool lemonOn = boundPlayer.lemonMishapActive; // Lemon Mishap
        if (_spiderBadge != null) _spiderBadge.gameObject.SetActive(false);
        if (_siblingBadge != null) _siblingBadge.gameObject.SetActive(false);
        bool spiderOn = boundPlayer.mutantSpiderPending > 0; // Mutant Spider
        bool siblingOn = boundPlayer.siblingMarked || boundPlayer.siblingAttacking; // Sibling Rivalry: marcado, o tirando en el ataque en curso
        if (_turnShieldBadge != null) _turnShieldBadge.gameObject.SetActive(false);
        bool turnShieldOn = boundPlayer.health > 0 && isTurn && gm != null && gm.TurnShieldActive(boundPlayer); // Trinity Shield / Get Out of Jail Card (solo en su turno)
        if (_doubleLootBadge != null) _doubleLootBadge.gameObject.SetActive(false);
        int dblLoot = boundPlayer.doubleLootStacks;
        if (_mustAttackBadge != null) _mustAttackBadge.gameObject.SetActive(false);
        if (_extraAttackSword != null) _extraAttackSword.gameObject.SetActive(false);
        int extraAtkN = boundPlayer.health > 0 && isTurn ? boundPlayer.extraAttacksBadge : 0;
        int mustN = boundPlayer.health > 0 && isTurn ? boundPlayer.mustAttackAny + boundPlayer.mustAttackDeck : 0;
        string forcedName = gm.ForcedAttackMonsterNameFor(boundPlayer);
        bool mustOn = mustN > 0 || forcedName != null;
        bool compostOn = boundPlayer.compostPending > 0;
        int crystalN = boundPlayer.crystalBallNumber;
        if (_telepathyBadge != null) _telepathyBadge.gameObject.SetActive(false);
        if (_redCandleBadge != null) _redCandleBadge.gameObject.SetActive(false);
        int telepathyN = boundPlayer.telepathyNumber, redCandleN = boundPlayer.redCandleNumber;
        int tempHp = boundPlayer.tempHealthBonus;
        int roomHp = GameManager.Instance != null && boundPlayer.health > 0 ? GameManager.Instance.RoomMaxHealthBonusOf(boundPlayer) : 0; // Maggy's Blessing
        int counterHp = CounterHealthBonus(boundPlayer, out _counterHpSource); // Hypercoagulation
        int counterAtk = CounterAttackBonus(boundPlayer, out _counterAtkSource); // Abyss
        int roomAtk = boundPlayer.health > 0 ? GameManager.RoomAttackBonusOf(boundPlayer) : 0; // habitación: también para quien no está en su turno
        int extraTurns = boundPlayer.extraTurns;
        bool boxOn = boundPlayer.unlimitedLootPlays, blankOn = boundPlayer.blankCardPending;
        if (!showLoot && rollBonus == 0 && atkBonus == 0 && !shield && prevent <= 0 && !braOn && tempHp <= 0 && roomHp <= 0 && counterHp <= 0 && counterAtk <= 0 && roomAtk <= 0 && extraTurns <= 0 && skipN <= 0 && !boxOn && !blankOn && !compostOn && crystalN <= 0 && dblLoot <= 0 && !mustOn && extraAtkN <= 0 && !mirrorOn && !holyOn && !lemonOn && !turnShieldOn && telepathyN <= 0 && redCandleN <= 0 && !spiderOn && !siblingOn && curses.Count == 0) { HideCursePanel(); _holyWasOn = false; _lemonWasOn = false; _turnShieldWasOn = false; return; } // sin bufos: no hay fila

        // Bordes del texto del nombre (no del cuadro entero): si el nombre cambió, primero se regenera su malla
        if (playerNameText3D.havePropertiesChanged) playerNameText3D.ForceMeshUpdate();
        var b = nameR.bounds;
        var tb = playerNameText3D.textBounds;
        if (tb.size.x > 0.0001f)
        {
            var nt = playerNameText3D.transform;
            Vector3 w1 = nt.TransformPoint(tb.min), w2 = nt.TransformPoint(tb.max);
            b = new Bounds((w1 + w2) * 0.5f, new Vector3(Mathf.Abs(w2.x - w1.x), Mathf.Abs(w2.y - w1.y), 0.01f));
        }
        bool left = currentCorner == Corner.TopLeft || currentCorner == Corner.BottomLeft;
        float dir = left ? 1f : -1f;
        float cursor = left ? b.max.x : b.min.x;
        float y = b.center.y, z = playerNameText3D.transform.position.z;
        float h = statusBadgeHeight;

        if (showLoot)
        {
            if (_lootBackBadge == null) _lootBackBadge = NewBadgeSprite(transform, "LootPlayBadge", Resources.Load<Sprite>("Cards/Back/Loot_Back"), nameR, 1);
            if (_lootBackBadge.sprite != null) PlaceInRow(_lootBackBadge, ref cursor, dir, y, z, h * 1.5f);
            int lp = boundPlayer.lootPlaysRemaining + boundPlayer.bonusLootPlays; // Library Card
            AddHover(new[] { _lootBackBadge }, "Jugar Loot", lp > 1 ? $"Puedes jugar {lp} cartas de Loot este turno." : "Puedes jugar 1 carta de Loot este turno.", new Color(0.85f, 0.72f, 0.45f));
        }
        if (rollBonus != 0)
        {
            if (_rollBuffDie == null)
            {
                _rollBuffDie = NewBadgeSprite(transform, "RollBuffDie", Resources.Load<Sprite>("Elementos/icon_dice"), nameR, 2);
                _rollBuffText = NewBadgeText(_rollBuffDie, attackText3D, nameR, 3);
            }
            bool debuff = rollBonus < 0;
            _rollBuffDie.color = debuff ? new Color(1f, 0.2f, 0.2f, 1f) : new Color(0.35f, 1f, 0.4f, 1f); // verde = bufo, rojo = debufo
            if (_rollBuffDie.sprite != null)
            {
                _rollBuffText.text = rollBonus > 0 ? $"+{rollBonus}" : rollBonus.ToString();
                PlaceInRow(_rollBuffDie, ref cursor, dir, y, z, h);
                // Detalle por fuente: solo se nombran las cartas que realmente dan la bonificación
                var lines = new System.Collections.Generic.List<string>();
                if (tempRoll != 0) lines.Add($"{(tempRoll > 0 ? "+" : "")}{tempRoll} a tus tiradas de dado hasta el final del turno");
                lines.AddRange(rollParts);
                if (nextAtkMod != 0) lines.Add($"{(nextAtkMod > 0 ? "+" : "")}{nextAtkMod} a tu próxima tirada de ataque este turno");
                AddHover(new[] { _rollBuffDie }, debuff ? "Penalización de tirada" : "Bonificación de tirada", string.Join("\n", lines), debuff ? new Color(1f, 0.3f, 0.3f) : new Color(0.35f, 1f, 0.4f));
            }
        }
        if (atkBonus != 0)
        {
            if (_atkBuffSword == null)
            {
                _atkBuffSword = NewBadgeSprite(transform, "AttackBuffSword", Resources.Load<Sprite>("Elementos/icon_weapon"), nameR, 2);
                _atkBuffSword.color = new Color(1f, 0.15f, 0.15f, 1f); // espada roja
                _atkBuffText = NewBadgeText(_atkBuffSword, attackText3D, nameR, 3);
            }
            if (_atkBuffSword.sprite != null)
            {
                _atkBuffText.text = atkBonus > 0 ? $"+{atkBonus}" : atkBonus.ToString();
                PlaceInRow(_atkBuffSword, ref cursor, dir, y, z, h);
                AddHover(new[] { _atkBuffSword }, "Bonificación de ataque", $"{(atkBonus > 0 ? "+" : "")}{atkBonus} de ataque" + (isTurn && AvailableRollAttackBonus(boundPlayer) > 0 ?  $" ({RollAttackBonusSources(boundPlayer)} en tu primera tirada de ataque del turno)." : " hasta el final del turno."), new Color(1f, 0.3f, 0.3f));
            }
        }
        if (roomHp > 0)
        {
            if (_roomHpHeart == null)
            {
                _roomHpHeart = NewBadgeSprite(transform, "RoomHpHeart", Resources.Load<Sprite>("Elementos/Icon_Large_HeartFull_WhiteOutline"), nameR, 2);
                _roomHpText = NewBadgeText(_roomHpHeart, attackText3D, nameR, 3);
            }
            if (_roomHpHeart.sprite != null)
            {
                _roomHpText.text = $"+{roomHp}";
                PlaceInRow(_roomHpHeart, ref cursor, dir, y, z, h);
                float hs = Mathf.Max(0.0001f, _roomHpHeart.transform.lossyScale.y);
                _roomHpText.transform.localScale = Vector3.one * (h * 1.6f / hs);
                _roomHpText.transform.localPosition = Vector3.zero;
                AddHover(new[] { _roomHpHeart }, "Maggy's Blessing", $"+{roomHp} de vida mientras esta habitación esté activa.", new Color(1f, 0.35f, 0.35f));
            }
        }
        if (counterHp > 0)
        {
            if (_counterHpHeart == null)
            {
                _counterHpHeart = NewBadgeSprite(transform, "CounterHpHeart", Resources.Load<Sprite>("Elementos/Icon_Large_HeartFull_WhiteOutline"), nameR, 2);
                _counterHpText = NewBadgeText(_counterHpHeart, attackText3D, nameR, 3);
            }
            if (_counterHpHeart.sprite != null)
            {
                _counterHpText.text = $"+{counterHp}";
                PlaceInRow(_counterHpHeart, ref cursor, dir, y, z, h);
                float hs = Mathf.Max(0.0001f, _counterHpHeart.transform.lossyScale.y);
                _counterHpText.transform.localScale = Vector3.one * (h * 1.6f / hs);
                _counterHpText.transform.localPosition = Vector3.zero;
                AddHover(new[] { _counterHpHeart }, _counterHpSource ?? "Vida extra", $"+{counterHp} de vida por los contadores sobre este objeto.", new Color(1f, 0.35f, 0.35f));
            }
        }
        if (roomAtk > 0)
        {
            if (_roomAtkSword == null)
            {
                _roomAtkSword = NewBadgeSprite(transform, "RoomAtkSword", Resources.Load<Sprite>("Elementos/icon_weapon"), nameR, 2);
                _roomAtkSword.color = new Color(1f, 0.15f, 0.15f, 1f); // espada roja: ataque
                _roomAtkText = NewBadgeText(_roomAtkSword, attackText3D, nameR, 3);
            }
            if (_roomAtkSword.sprite != null)
            {
                _roomAtkText.text = $"+{roomAtk}";
                PlaceInRow(_roomAtkSword, ref cursor, dir, y, z, h);
                string roomName = gm != null && gm.CurrentRoom != null ? gm.CurrentRoom.cardName : "Habitación";
                AddHover(new[] { _roomAtkSword }, roomName, $"+{roomAtk} de ataque mientras esta habitación esté activa.", new Color(1f, 0.3f, 0.3f));
            }
        }
        if (counterAtk > 0)
        {
            if (_counterAtkSword == null)
            {
                _counterAtkSword = NewBadgeSprite(transform, "CounterAtkSword", Resources.Load<Sprite>("Elementos/icon_weapon"), nameR, 2);
                _counterAtkSword.color = new Color(1f, 0.15f, 0.15f, 1f); // espada roja: daño
                _counterAtkText = NewBadgeText(_counterAtkSword, attackText3D, nameR, 3);
            }
            if (_counterAtkSword.sprite != null)
            {
                _counterAtkText.text = $"+{counterAtk}";
                PlaceInRow(_counterAtkSword, ref cursor, dir, y, z, h);
                AddHover(new[] { _counterAtkSword }, _counterAtkSource ?? "Daño extra", $"+{counterAtk} de daño por los contadores sobre este objeto (+1 por cada 2).", new Color(1f, 0.3f, 0.3f));
            }
        }
        if (tempHp > 0)
        {
            // "+N♥ hasta el final del turno" (The Lovers, The Chariot): corazón rosa con +N
            if (_tempHpHeart == null)
            {
                _tempHpHeart = NewBadgeSprite(transform, "TempHpHeart", Resources.Load<Sprite>("Elementos/Icon_Large_HeartFull_WhiteOutline_Pink"), nameR, 2);
                _tempHpText = NewBadgeText(_tempHpHeart, attackText3D, nameR, 3);
            }
            if (_tempHpHeart.sprite != null)
            {
                _tempHpText.text = $"+{tempHp}";
                PlaceInRow(_tempHpHeart, ref cursor, dir, y, z, h);
                float hs = Mathf.Max(0.0001f, _tempHpHeart.transform.lossyScale.y);
                _tempHpText.transform.localScale = Vector3.one * (h * 1.6f / hs);
                _tempHpText.transform.localPosition = Vector3.zero;
                AddHover(new[] { _tempHpHeart }, "Vida temporal", $"+{tempHp} de vida hasta el final del turno.", new Color(1f, 0.45f, 0.75f));
            }
        }
        if (extraTurns > 0)
        {
            // The Sun: sol pequeño = jugarás un turno extra después de este
            if (_extraTurnSun == null) _extraTurnSun = NewBadgeSprite(transform, "ExtraTurnSun", Resources.Load<Sprite>("Elementos/icon_sun"), nameR, 2);
            if (_extraTurnSun.sprite != null)
            {
                PlaceInRow(_extraTurnSun, ref cursor, dir, y, z, h);
                AddHover(new[] { _extraTurnSun }, "Turno extra", extraTurns > 1 ? $"Jugarás {extraTurns} turnos extra después de este." : "Jugarás un turno extra después de este.", new Color(1f, 0.8f, 0.2f));
            }
        }
        if (skipN > 0)
        {
            // Famine: el símbolo rojo de No! = pierde su siguiente turno
            if (_skipTurnBadge == null)
                _skipTurnBadge = NewBadgeSprite(transform, "SkipTurnDebuff", Resources.Load<Sprite>("Elementos/icon_no"), nameR, 2);
            if (_skipTurnBadge.sprite != null)
            {
                PlaceInRow(_skipTurnBadge, ref cursor, dir, y, z, h);
                AddHover(new[] { _skipTurnBadge }, "Pierde su turno", skipN > 1 ? $"Pierde sus próximos {skipN} turnos." : "Pierde su siguiente turno.", new Color(1f, 0.3f, 0.3f), new Color(0.35f, 0.05f, 0.05f));
            }
        }
        if (mirrorOn)
        {
            if (_mirrorBadge == null) _mirrorBadge = NewBadgeSprite(transform, "MirrorBuff", Resources.Load<Sprite>("Elementos/icon_mirror") ?? MirrorIconSprite(), nameR, 2); // icono pixel del espejo (el dibujado solo si falta)
            if (_mirrorBadge.sprite != null)
            {
                PlaceInRow(_mirrorBadge, ref cursor, dir, y, z, h);
                AddHover(new[] { _mirrorBadge }, "The Mirror", "Gana +1 tesoro por cada monstruo que muera este turno.", new Color(0.6f, 0.85f, 1f));
            }
        }
        if (boxOn)
        {
            // Box!: reverso de Loot dorado con destellos = cartas de Loot ilimitadas este turno
            if (_boxBadge == null)
            {
                _boxBadge = NewBadgeSprite(transform, "BoxUnlimitedLoot", Resources.Load<Sprite>("Elementos/icon_loot_back_gold"), nameR, 2);
                _boxSparkles = new SpriteRenderer[BoxSparklePos.Length];
                for (int i = 0; i < _boxSparkles.Length; i++)
                {
                    _boxSparkles[i] = NewBadgeSprite(_boxBadge.transform, "Sparkle" + i, SparkleSprite(), nameR, 3);
                    _boxSparkles[i].transform.localPosition = Vector3.zero;
                }
            }
            if (_boxBadge.sprite != null)
            {
                PlaceInRow(_boxBadge, ref cursor, dir, y, z, h * 1.5f);
                AddHover(new[] { _boxBadge }, "Box!", "Puedes jugar cualquier cantidad de cartas de Loot hasta el final del turno.", new Color(1f, 0.78f, 0.2f));
            }
        }
        if (blankOn)
        {
            // Blank Card: la próxima carta de Loot que juegues este turno se copia
            if (_blankCardBadge == null) _blankCardBadge = NewBadgeSprite(transform, "BlankCardPending", Resources.Load<Sprite>("Elementos/icon_blank_card"), nameR, 2);
            if (_blankCardBadge.sprite != null)
            {
                PlaceInRow(_blankCardBadge, ref cursor, dir, y, z, h * 1.3f);
                AddHover(new[] { _blankCardBadge }, "Blank Card", "La próxima carta de Loot (no trinket) que juegues este turno se copia.", new Color(0.85f, 0.85f, 0.9f));
            }
        }
        if (compostOn)
        {
            // Compost: mosca marrón con aura verde = el próximo looteo (de cualquier jugador) sale del descarte de Loot
            if (_compostBadge == null)
            {
                _compostBadge = NewBadgeSprite(transform, "CompostPending", Resources.Load<Sprite>("Elementos/icon_compost_fly"), nameR, 2);
                _compostMotes = new SpriteRenderer[CompostMoteCount];
                for (int i = 0; i < CompostMoteCount; i++)
                {
                    // la mitad detrás de la mosca y la mitad delante, para que la envuelvan
                    _compostMotes[i] = NewBadgeSprite(_compostBadge.transform, "Mote" + i, SoftDotSprite(), nameR, i % 2 == 0 ? 1 : 3);
                    _compostMotes[i].transform.localPosition = Vector3.zero;
                }
            }
            if (_compostBadge.sprite != null)
            {
                PlaceInRow(_compostBadge, ref cursor, dir, y, z, h * 1.4f);
                AddHover(new[] { _compostBadge }, "Compost", "La próxima vez que un jugador fuera a lootear, lootea desde la cima del descarte de Loot en su lugar.", new Color(0.45f, 0.85f, 0.3f));
            }
        }
        if (extraAtkN > 0)
        {
            // Buff "puedes atacar veces adicionales": la espada de las estadísticas de los monstruos, dorada; con 2+ lleva el número
            if (_extraAttackSword == null)
            {
                _extraAttackSword = NewBadgeSprite(transform, "ExtraAttackBuff", Resources.Load<Sprite>("Elementos/monster_icon_sword"), nameR, 2);
                _extraAttackSword.color = new Color(1f, 0.82f, 0.22f, 1f);
                _extraAttackText = NewBadgeText(_extraAttackSword, attackText3D, nameR, 3);
            }
            if (_extraAttackSword.sprite != null)
            {
                bool unlimited = extraAtkN >= 15;
                _extraAttackText.text = unlimited ? "+" : extraAtkN > 1 ? extraAtkN.ToString() : "";
                _extraAttackText.color = Color.white;
                PlaceInRow(_extraAttackSword, ref cursor, dir, y, z, h * 1.2f);
                float es = Mathf.Max(0.0001f, _extraAttackSword.transform.lossyScale.y);
                _extraAttackText.transform.localScale = Vector3.one * (h * 1.2f / es);
                _extraAttackText.transform.localPosition = Vector3.zero;
                string body = unlimited ? "Puedes atacar cualquier cantidad de veces este turno."
                    : extraAtkN > 1 ? $"Puedes atacar {extraAtkN} veces más este turno (no es obligatorio)."
                    : "Puedes atacar una vez más este turno (no es obligatorio).";
                AddHover(new[] { _extraAttackSword }, "Ataques disponibles", body, new Color(1f, 0.82f, 0.22f));
            }
        }
        if (mustOn)
        {
            // Debuff "debes atacar": la vena de enfado de los monstruos atacados, con cuántas veces queda
            if (_mustAttackBadge == null)
            {
                _mustAttackBadge = NewBadgeSprite(transform, "MustAttackDebuff", Resources.Load<Sprite>("Elementos/AngerVein"), nameR, 2);
                _mustAttackText = NewBadgeText(_mustAttackBadge, attackText3D, nameR, 3);
            }
            if (_mustAttackBadge.sprite != null)
            {
                _mustAttackText.text = mustN > 0 ? mustN.ToString() : "";
                _mustAttackText.color = Color.white;
                PlaceInRow(_mustAttackBadge, ref cursor, dir, y, z, h * 1.3f);
                float ms = Mathf.Max(0.0001f, _mustAttackBadge.transform.lossyScale.y);
                _mustAttackText.transform.localScale = Vector3.one * (h * 1.3f / ms);
                _mustAttackText.transform.localPosition = Vector3.zero;
                var lines = new System.Collections.Generic.List<string>();
                bool bloodCurse = false;
                foreach (var c in boundPlayer.passiveItems) if (c != null && c.curseMustAttack) bloodCurse = true;
                foreach (var c in boundPlayer.activeItems) if (c != null && c.curseMustAttack) bloodCurse = true;
                if (bloodCurse && boundPlayer.mustAttackAny > 0 && boundPlayer.mustAttackDeck <= 0 && mustN == 1)
                    lines.Add("Curse of Blood Lust: tu ataque de este turno es obligatorio (reemplaza a tu ataque opcional). No puedes terminar el turno sin atacar si eres capaz.");
                else if (mustN > 0) lines.Add(GameManager.MandatoryAttackHint(boundPlayer) + ". No puedes terminar el turno hasta hacerlo.");
                if (forcedName != null) lines.Add(gm.ForcedAttackHint + ".");
                lines.Add("Si se acaba el tiempo sin hacerlo, descartas 1 carta de Loot.");
                AddHover(new[] { _mustAttackBadge }, "Debes atacar", string.Join("\n", lines), new Color(1f, 0.3f, 0.3f), new Color(0.35f, 0.05f, 0.05f));
            }
        }
        if (dblLoot > 0)
        {
            // Two of Clubs: reverso de Loot con "x2" (x4 con dos copias) = lootea el doble hasta el final del turno
            if (_doubleLootBadge == null)
            {
                _doubleLootBadge = NewBadgeSprite(transform, "DoubleLootBuff", Resources.Load<Sprite>("Cards/Back/Loot_Back"), nameR, 2);
                _doubleLootText = NewBadgeText(_doubleLootBadge, attackText3D, nameR, 3);
            }
            if (_doubleLootBadge.sprite != null)
            {
                int mult = 1 << Mathf.Min(dblLoot, 3);
                _doubleLootText.text = "x" + mult;
                _doubleLootText.color = Color.white;
                PlaceInRow(_doubleLootBadge, ref cursor, dir, y, z, h * 1.5f);
                float ds = Mathf.Max(0.0001f, _doubleLootBadge.transform.lossyScale.y);
                _doubleLootText.transform.localScale = Vector3.one * (h * 1.4f / ds);
                _doubleLootText.transform.localPosition = Vector3.zero;
                AddHover(new[] { _doubleLootBadge }, "Two of Clubs", $"Hasta el final del turno, cada vez que fueras a lootear, looteas {(mult == 2 ? "el doble" : "x" + mult)} de esa cantidad.", new Color(0.9f, 0.9f, 0.9f), new Color(0.28f, 0.28f, 0.3f));
            }
        }
        if (crystalN > 0)
        {
            // Crystal Ball: la bola de cristal con el número elegido para la próxima tirada
            if (_crystalBadge == null)
            {
                _crystalBadge = NewBadgeSprite(transform, "CrystalBallPrediction", Resources.Load<Sprite>("Elementos/icon_crystal_ball"), nameR, 2);
                _crystalText = NewBadgeText(_crystalBadge, attackText3D, nameR, 3);
            }
            if (_crystalBadge.sprite != null)
            {
                _crystalText.text = crystalN.ToString();
                _crystalText.color = new Color(0.45f, 0.1f, 0.45f, 1f);
                PlaceInRow(_crystalBadge, ref cursor, dir, y, z, h * 1.3f);
                float cs = Mathf.Max(0.0001f, _crystalBadge.transform.lossyScale.y);
                _crystalText.transform.localScale = Vector3.one * (h * 1.6f / cs);
                _crystalText.transform.localPosition = Vector3.zero;
                AddHover(new[] { _crystalBadge }, "Crystal Ball", $"Si la próxima tirada es un {crystalN}, lootea 3.", new Color(1f, 0.55f, 1f), new Color(0.32f, 0.06f, 0.34f));
            }
        }
        if (telepathyN > 0)
        {
            if (_telepathyBadge == null)
            {
                _telepathyBadge = NewBadgeSprite(transform, "TelepathyForDummies", Resources.Load<Sprite>("Elementos/telepathy_icon"), nameR, 2);
                _telepathyText = NewBadgeText(_telepathyBadge, attackText3D, nameR, 3);
            }
            if (_telepathyBadge.sprite != null)
            {
                _telepathyText.text = telepathyN.ToString();
                _telepathyText.color = Color.white;
                PlaceInRow(_telepathyBadge, ref cursor, dir, y, z, h * 1.3f);
                float ts = Mathf.Max(0.0001f, _telepathyBadge.transform.lossyScale.y);
                _telepathyText.transform.localScale = Vector3.one * (h * 1.6f / ts);
                _telepathyText.transform.localPosition = Vector3.zero;
                AddHover(new[] { _telepathyBadge }, "Telepathy for Dummies", $"Puede cambiar el resultado de su próxima tirada de este turno a {telepathyN}.", new Color(1f, 0.9f, 0.35f), new Color(0.25f, 0.2f, 0.4f));
            }
        }
        if (redCandleN > 0)
        {
            if (_redCandleBadge == null)
            {
                _redCandleBadge = NewBadgeSprite(transform, "RedCandle", Resources.Load<Sprite>("Elementos/red_candle_icon"), nameR, 2);
                _redCandleText = NewBadgeText(_redCandleBadge, attackText3D, nameR, 3);
            }
            if (_redCandleBadge.sprite != null)
            {
                _redCandleText.text = redCandleN.ToString();
                _redCandleText.color = Color.white;
                PlaceInRow(_redCandleBadge, ref cursor, dir, y, z, h * 1.3f);
                float rs = Mathf.Max(0.0001f, _redCandleBadge.transform.lossyScale.y);
                _redCandleText.transform.localScale = Vector3.one * (h * 1.6f / rs);
                _redCandleText.transform.localPosition = Vector3.zero;
                AddHover(new[] { _redCandleBadge }, "Red Candle", $"Hasta el final del turno, cada vez que salga un {redCandleN}, causa 1 de daño a un monstruo o jugador.", new Color(1f, 0.45f, 0.4f), new Color(0.35f, 0.08f, 0.08f));
            }
        }
        if (holyOn)
        {
            if (_holyBadge == null) _holyBadge = NewBadgeSprite(transform, "HolyMantle", Resources.Load<Sprite>("Elementos/holy_mantle_icon"), nameR, 2);
            if (_holyBadge.sprite != null)
            {
                PlaceInRow(_holyBadge, ref cursor, dir, y, z, h * 1.3f);
                if (!_holyWasOn) { var ht = _holyBadge.transform; ht.DOKill(true); ht.DOPunchScale(ht.localScale * 0.6f, 0.45f, 6, 0.6f).SetLink(ht.gameObject); } // aparece con un salto
                AddHover(new[] { _holyBadge }, "Holy Mantle", "La próxima vez que fueras a morir este turno, se previene la muerte (quedas con 1♥). Si es tu turno, se cancela todo lo que no se haya resuelto y el turno termina.", new Color(0.55f, 0.8f, 1f));
            }
        }
        _holyWasOn = holyOn;
        if (lemonOn)
        {
            if (_lemonBadge == null) _lemonBadge = NewBadgeSprite(transform, "LemonMishap", Resources.Load<Sprite>("Elementos/lemon_mishap_icon"), nameR, 2);
            if (_lemonBadge.sprite != null)
            {
                PlaceInRow(_lemonBadge, ref cursor, dir, y, z, h * 1.3f);
                if (!_lemonWasOn) { var lt = _lemonBadge.transform; lt.DOKill(true); lt.DOPunchScale(lt.localScale * 0.6f, 0.45f, 6, 0.6f).SetLink(lt.gameObject); } // aparece con un salto
                AddHover(new[] { _lemonBadge }, "Lemon Mishap", "Hasta el final del turno, cada vez que un jugador realice una tirada de ataque de 1 o 2, causa 1 de daño a cada monstruo.", new Color(0.85f, 0.95f, 0.35f));
            }
        }
        _lemonWasOn = lemonOn;
        if (spiderOn)
        {
            if (_spiderBadge == null) _spiderBadge = NewBadgeSprite(transform, "MutantSpider", Resources.Load<Sprite>("Elementos/mutant_spider_icon"), nameR, 2);
            if (_spiderBadge.sprite != null)
            {
                PlaceInRow(_spiderBadge, ref cursor, dir, y, z, h * 1.3f);
                if (!_spiderWasOn) { var stt = _spiderBadge.transform; stt.DOKill(true); stt.DOPunchScale(stt.localScale * 0.6f, 0.45f, 6, 0.6f).SetLink(stt.gameObject); } // aparece con un salto
                AddHover(new[] { _spiderBadge }, "Mutant Spider", "La próxima vez que un jugador fuera a tirar un dado, tira 4 dados en su lugar y este jugador elige uno como resultado.", new Color(0.55f, 0.85f, 0.45f));
            }
        }
        _spiderWasOn = spiderOn;
        if (siblingOn)
        {
            if (_siblingBadge == null) _siblingBadge = NewBadgeSprite(transform, "SiblingRivalry", Resources.Load<Sprite>("Elementos/sibling_rivalry_icon"), nameR, 2);
            if (_siblingBadge.sprite != null)
            {
                PlaceInRow(_siblingBadge, ref cursor, dir, y, z, h * 1.3f);
                if (!_siblingWasOn) { var sbt = _siblingBadge.transform; sbt.DOKill(true); sbt.DOPunchScale(sbt.localScale * 0.6f, 0.45f, 6, 0.6f).SetLink(sbt.gameObject); } // aparece con un salto
                AddHover(new[] { _siblingBadge }, "Sibling Rivalry", boundPlayer.siblingAttacking && !boundPlayer.siblingMarked
                    ? "Este jugador ataca junto al jugador activo: hace una tirada de ataque después de cada tirada del activo. Si da el golpe final, también gana las recompensas."
                    : "La próxima vez que el jugador activo declare un ataque en este turno, este jugador hace una tirada de ataque después de cada tirada de ataque del activo. Si da el golpe final, también gana las recompensas.", new Color(1f, 0.5f, 0.4f), new Color(0.35f, 0.08f, 0.08f));
            }
        }
        _siblingWasOn = siblingOn;
        if (turnShieldOn)
        {
            if (_turnShieldBadge == null) _turnShieldBadge = NewBadgeSprite(transform, "TurnShield", Resources.Load<Sprite>("Elementos/trinity_shield_icon"), nameR, 2);
            if (_turnShieldBadge.sprite != null)
            {
                PlaceInRow(_turnShieldBadge, ref cursor, dir, y, z, h * 1.3f);
                if (!_turnShieldWasOn) { var st = _turnShieldBadge.transform; st.DOKill(true); st.DOPunchScale(st.localScale * 0.6f, 0.45f, 6, 0.6f).SetLink(st.gameObject); } // aparece con un salto
                string src = boundPlayer.jailShield ? "Get Out of Jail Card" : "Trinity Shield";
                AddHover(new[] { _turnShieldBadge }, src, "Los otros jugadores no pueden jugar cartas de Loot ni activar objetos en este turno.", new Color(0.45f, 0.75f, 1f));
            }
        }
        _turnShieldWasOn = turnShieldOn;
        if (prevent > 0 || braOn)
        {
            // "Previene el próximo N de daño": corazón azul con +N (Mom's Bra: "1")
            if (_preventHeart == null)
            {
                _preventHeart = NewBadgeSprite(transform, "PreventHeart", Resources.Load<Sprite>("Elementos/Icon_Large_HeartFull_WhiteOutline_Blue"), nameR, 2);
                _preventText = NewBadgeText(_preventHeart, attackText3D, nameR, 3);
            }
            if (_preventHeart.sprite != null)
            {
                _preventText.text = prevent > 0 ? prevent.ToString() : "1";
                PlaceInRow(_preventHeart, ref cursor, dir, y, z, h);
                // El corazón tiene una escala muy chica (sprite grande): el número se escala aparte para que se lea encima
                float hs = Mathf.Max(0.0001f, _preventHeart.transform.lossyScale.y);
                _preventText.transform.localScale = Vector3.one * (h * 1.6f / hs);
                _preventText.transform.localPosition = Vector3.zero;
                var pt = new System.Text.StringBuilder();
                if (boundPlayer.damagePrevention > 0) pt.Append($"Previene los próximos {boundPlayer.damagePrevention} de daño que recibas este turno.");
                if (boundPlayer.damageInstanceCap > 0) { if (pt.Length > 0) pt.Append("\n"); pt.Append($"Previene la próxima instancia de hasta {boundPlayer.damageInstanceCap} de daño que recibas este turno."); }
                if (braOn) { if (pt.Length > 0) pt.Append("\n"); pt.Append("Mom's Bra: la próxima instancia de daño que recibas se reduce a 1."); }
                AddHover(new[] { _preventHeart }, "Prevención de daño", pt.ToString(), new Color(0.35f, 0.6f, 1f));
            }
        }
        if (shield)
        {
            // "Previene la próxima instancia de daño": dos corazones azules, uno encima del otro en diagonal
            if (_shieldHeartA == null)
            {
                var heart = Resources.Load<Sprite>("Elementos/Icon_Large_HeartFull_WhiteOutline_Blue");
                _shieldHeartA = NewBadgeSprite(transform, "ShieldHeartA", heart, nameR, 2);
                _shieldHeartB = NewBadgeSprite(transform, "ShieldHeartB", heart, nameR, 3);
            }
            if (_shieldHeartA.sprite != null)
            {
                float hh = h * 0.8f;
                _shieldHeartA.gameObject.SetActive(true); _shieldHeartB.gameObject.SetActive(true);
                FitHeight(_shieldHeartA, hh); FitHeight(_shieldHeartB, hh);
                float w = _shieldHeartA.sprite.bounds.size.x * _shieldHeartA.transform.lossyScale.x;
                float cx = cursor + dir * (statusBadgeGap + w * 0.8f);
                _shieldHeartA.transform.position = new Vector3(cx - dir * w * 0.25f, y + hh * 0.2f, z);
                _shieldHeartB.transform.position = new Vector3(cx + dir * w * 0.25f, y - hh * 0.2f, z);
                cursor += dir * (statusBadgeGap + w * 1.5f);
                AddHover(new[] { _shieldHeartA, _shieldHeartB }, "Escudo", "Previene la próxima instancia de daño que recibas este turno.", new Color(0.35f, 0.6f, 1f));
            }
        }
        if (curses.Count > 0)
        {
            // Calavera morada: el jugador tiene maldiciones. Al pasar el mouse se listan encima del icono.
            if (_curseSkull == null)
            {
                var sk = PurpleSkullSprite();
                if (sk != null)
                {
                    _curseSkull = NewBadgeSprite(transform, "CurseSkull", sk, nameR, 2);
                    // Clic en la calavera: lista de las maldiciones (con su vista previa al elegir una)
                    var col = _curseSkull.gameObject.AddComponent<BoxCollider2D>();
                    col.size = sk.bounds.size * 1.2f;
                    col.offset = sk.bounds.center;
                    _curseSkull.gameObject.AddComponent<CurseIconClick>().display = this;
                }
            }
            if (_curseSkull != null)
            {
                PlaceInRow(_curseSkull, ref cursor, dir, y, z, h);
                var sb = new System.Text.StringBuilder();
                foreach (var c in curses)
                {
                    string txt = c.hiddenCurse && c.monsterDiceOnOwnerTurn > 0 ? $"Los monstruos tienen +{c.monsterDiceOnOwnerTurn} al dado en tu turno." // Baby Haunt: solo el debufo
                        : !string.IsNullOrEmpty(c.description) ? c.description : (c.passiveTriggers != null && c.passiveTriggers.Count > 0 && !string.IsNullOrEmpty(c.passiveTriggers[0].description) ? c.passiveTriggers[0].description : "");
                    if (sb.Length > 0) sb.Append("\n\n");
                    sb.Append("<color=#C58AF0><b>").Append(c.cardName).Append("</b></color>");
                    if (!string.IsNullOrEmpty(txt)) sb.Append("\n").Append(txt);
                }
                _hoverEntries.Add(new HoverEntry { renderers = new[] { _curseSkull }, text = sb.ToString(), accent = new Color(0.65f, 0.28f, 0.85f) });
            }
        }
        else HideCursePanel();
    }

    // ---- Maldiciones del jugador: calavera morada con panel al pasar el mouse ----
    private SpriteRenderer _curseSkull;
    private List<CardData> _curseCards = new List<CardData>();
    private GameObject _cursePanel;
    private int _cursePanelSignature;
    private static Sprite s_purpleSkull;

    private static List<CardData> CurseCards(PlayerData p)
    {
        var list = new List<CardData>();
        if (p == null) return list;
        if (p.passiveItems != null) foreach (var c in p.passiveItems) if (GameManager.IsCurse(c)) list.Add(c);
        if (p.activeItems != null) foreach (var c in p.activeItems) if (GameManager.IsCurse(c)) list.Add(c);
        // Maldiciones ocultas (Baby Haunt): no son maldiciones de verdad, pero se avisan en la calavera
        if (p.passiveItems != null) foreach (var c in p.passiveItems) if (c != null && c.hiddenCurse && !list.Contains(c)) list.Add(c);
        if (p.activeItems != null) foreach (var c in p.activeItems) if (c != null && c.hiddenCurse && !list.Contains(c)) list.Add(c);
        return list;
    }

    /// <summary>La calavera negra se recolorea en morado (conserva su silueta / transparencia).</summary>
    private static Sprite PurpleSkullSprite()
    {
        if (s_purpleSkull != null) return s_purpleSkull;
        var src = Resources.Load<Sprite>("Elementos/icon_skull");
        if (src == null || src.texture == null) return null;
        var tex = src.texture;
        Color32[] px;
        try { px = tex.GetPixels32(); } catch { return src; }
        var outPx = new Color32[px.Length];
        for (int i = 0; i < px.Length; i++)
        {
            var c = px[i];
            float lum = (c.r + c.g + c.b) / (3f * 255f);
            float a = (c.a / 255f) * (1f - lum); // negro = calavera, blanco/transparente = fondo
            outPx[i] = new Color32(165, 70, 215, (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255));
        }
        // Borde negro: se agranda el lienzo y se pinta de negro alrededor de la silueta
        int w = tex.width, h = tex.height, r = Mathf.Max(2, w / 28), W = w + 2 * r, H = h + 2 * r;
        var fill = new float[W * H];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) fill[(y + r) * W + x + r] = outPx[y * w + x].a / 255f;
        var res = new Color32[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float a0 = fill[y * W + x];
                if (a0 > 0.5f) { res[y * W + x] = new Color32(165, 70, 215, 255); continue; }
                bool near = false;
                for (int dy = -r; dy <= r && !near; dy += 2)
                    for (int dx = -r; dx <= r; dx += 2)
                    {
                        if (dx * dx + dy * dy > r * r) continue;
                        int yy = y + dy, xx = x + dx;
                        if (yy < 0 || yy >= H || xx < 0 || xx >= W) continue;
                        if (fill[yy * W + xx] > 0.5f) { near = true; break; }
                    }
                res[y * W + x] = near ? new Color32(0, 0, 0, 255) : new Color32(0, 0, 0, 0);
            }
        var t2 = new Texture2D(W, H, TextureFormat.RGBA32, false);
        t2.SetPixels32(res); t2.Apply();
        s_purpleSkull = Sprite.Create(t2, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), src.pixelsPerUnit);
        return s_purpleSkull;
    }

    private void HideCursePanel() { if (_cursePanel != null) _cursePanel.SetActive(false); }

    // ---- Globo con la descripción de cada indicador (bufos, escudos, maldiciones) al pasar el mouse ----
    private struct HoverEntry { public SpriteRenderer[] renderers; public string text; public Color accent; public Color? bg; }
    private readonly List<HoverEntry> _hoverEntries = new List<HoverEntry>();

    private void AddHover(SpriteRenderer[] rs, string title, string body, Color accent, Color? bg = null)
    {
        string hex = ColorUtility.ToHtmlStringRGB(Color.Lerp(accent, Color.white, 0.25f));
        _hoverEntries.Add(new HoverEntry { renderers = rs, text = $"<color=#{hex}><b>{title}</b></color>\n{body}", accent = accent, bg = bg });
    }

    private void UpdateCurseHover()
    {
        if (_hoverEntries.Count == 0 || Camera.main == null) { HideCursePanel(); return; }
        var cam = Camera.main;
        var wp = cam.ScreenToWorldPoint(Input.mousePosition);
        int found = -1; Bounds b = default;
        for (int i = 0; i < _hoverEntries.Count && found < 0; i++)
        {
            var rs = _hoverEntries[i].renderers;
            if (rs == null) continue;
            foreach (var r in rs)
            {
                if (r == null || !r.gameObject.activeInHierarchy) continue;
                var rb = r.bounds; var q = wp; q.z = rb.center.z;
                if (rb.Contains(q)) { found = i; b = rb; break; }
            }
        }
        if (found < 0) { HideCursePanel(); return; }
        var e = _hoverEntries[found];

        int sig = (e.text ?? "").GetHashCode() * 31 + found;
        float camTop = cam.transform.position.y + cam.orthographicSize;
        bool below = b.max.y + 2.2f > camTop; // cerca del borde superior de la pantalla: el globo va debajo del icono
        if (_cursePanel == null || sig != _cursePanelSignature || below != _cursePanelBelow)
        {
            if (_cursePanel != null) Destroy(_cursePanel);
            _cursePanelSignature = sig; _cursePanelBelow = below;
            BuildCursePanel(below, e.text, e.accent, e.renderers[0], e.bg);
        }
        _cursePanel.SetActive(true);
        // El globo queda centrado sobre (o bajo) el icono; la punta apunta a él
        float halfW = cam.orthographicSize * cam.aspect;
        float cx = b.center.x;
        float shift = 0f;
        float left = cx - _curseBoxWidth * 0.5f, right = cx + _curseBoxWidth * 0.5f;
        float lim = cam.transform.position.x + halfW - 0.15f, lowLim = cam.transform.position.x - halfW + 0.15f;
        if (right > lim) shift = lim - right; else if (left < lowLim) shift = lowLim - left;
        _cursePanel.transform.position = new Vector3(cx + shift, below ? b.min.y - 0.12f : b.max.y + 0.12f, b.center.z);
        if (_cursePointer != null) _cursePointer.localPosition = new Vector3(-shift, _cursePointer.localPosition.y, 0f);
    }

    private bool _cursePanelBelow;
    private float _curseBoxWidth = 5f;
    private Transform _cursePointer;
    private static Sprite s_whiteSprite, s_triangleSprite;

    private static Sprite WhiteSprite()
    {
        if (s_whiteSprite != null) return s_whiteSprite;
        var t = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        var px = new Color32[16]; for (int i = 0; i < 16; i++) px[i] = new Color32(255, 255, 255, 255);
        t.SetPixels32(px); t.Apply();
        s_whiteSprite = Sprite.Create(t, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
        return s_whiteSprite;
    }

    private static Sprite TriangleSprite()
    {
        if (s_triangleSprite != null) return s_triangleSprite;
        const int n = 32;
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                // apunta hacia ABAJO: ancho máximo arriba, punta abajo
                float half = (n * 0.5f) * (y / (float)(n - 1));
                px[y * n + x] = Mathf.Abs(x - n * 0.5f + 0.5f) <= half ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
            }
        t.SetPixels32(px); t.Apply();
        s_triangleSprite = Sprite.Create(t, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);
        return s_triangleSprite;
    }

    /// <summary>Globo cuadrado oscuro con punta hacia la calavera y el texto del efecto de cada maldición.</summary>
    private void BuildCursePanel(bool below, string text, Color accent, SpriteRenderer like, Color? bgOverride = null)
    {
        _cursePanel = new GameObject("BadgeHoverPanel");
        _cursePanel.transform.SetParent(transform, true);
        int layer = like.sortingLayerID, order = like.sortingOrder + 200;
        var sb = new System.Text.StringBuilder(text ?? "");
        Color bg = Color.Lerp(new Color(0.05f, 0.05f, 0.07f, 0.96f), accent * 0.35f, 0.35f); bg.a = 0.96f; // fondo oscuro teñido del color del indicador
        if (bgOverride.HasValue) { bg = bgOverride.Value; bg.a = 0.96f; } // fondo propio (Crystal Ball: magenta oscuro)

        var tgo = new GameObject("Text");
        tgo.transform.SetParent(_cursePanel.transform, false);
        var t = tgo.AddComponent<TextMeshPro>();
        t.alignment = TextAlignmentOptions.TopLeft;
        t.color = Color.white;
        t.enableAutoSizing = false;
        t.fontSize = 2.6f;
        t.textWrappingMode = TextWrappingModes.Normal;
        if (attackText3D != null && attackText3D.font != null) t.font = attackText3D.font;
        float textW = 4.6f;
        t.rectTransform.pivot = new Vector2(0f, 1f); // la posición local es la esquina superior izquierda del texto
        t.rectTransform.sizeDelta = new Vector2(textW, 10f);
        t.text = sb.ToString();
        t.ForceMeshUpdate();
        float textH = Mathf.Max(0.6f, t.preferredHeight);
        _curseBoxWidth = textW + 0.5f;
        float boxH = textH + 0.4f;
        float tip = 0.28f;

        var box = new GameObject("Box");
        box.transform.SetParent(_cursePanel.transform, false);
        var bsr = box.AddComponent<SpriteRenderer>();
        bsr.sprite = WhiteSprite(); bsr.color = bg;
        bsr.sortingLayerID = layer; bsr.sortingOrder = order;
        box.transform.localScale = new Vector3(_curseBoxWidth, boxH, 1f);
        // borde morado fino
        var edge = new GameObject("Edge");
        edge.transform.SetParent(_cursePanel.transform, false);
        var esr = edge.AddComponent<SpriteRenderer>();
        esr.sprite = WhiteSprite(); esr.color = new Color(accent.r, accent.g, accent.b, 1f);
        esr.sortingLayerID = layer; esr.sortingOrder = order - 1;
        edge.transform.localScale = new Vector3(_curseBoxWidth + 0.08f, boxH + 0.08f, 1f);

        var ptr = new GameObject("Pointer");
        ptr.transform.SetParent(_cursePanel.transform, false);
        _cursePointer = ptr.transform;
        var psr = ptr.AddComponent<SpriteRenderer>();
        psr.sprite = TriangleSprite(); psr.color = bg;
        psr.sortingLayerID = layer; psr.sortingOrder = order;
        ptr.transform.localScale = new Vector3(tip * 1.4f, tip, 1f);

        // Posiciones relativas al ancla (punto junto a la calavera): arriba => el cuerpo sube; abajo => baja
        float dir = below ? -1f : 1f;
        ptr.transform.localPosition = new Vector3(0f, dir * tip * 0.5f, 0f);
        ptr.transform.localRotation = Quaternion.Euler(0f, 0f, below ? 180f : 0f);
        float boxCenterY = dir * (tip + boxH * 0.5f);
        box.transform.localPosition = new Vector3(0f, boxCenterY, 0f);
        edge.transform.localPosition = new Vector3(0f, boxCenterY, 0f);
        tgo.transform.localPosition = new Vector3(-textW * 0.5f, boxCenterY + textH * 0.5f, 0f);
        t.GetComponent<Renderer>().sortingLayerID = layer;
        t.GetComponent<Renderer>().sortingOrder = order + 1;
        _cursePanel.SetActive(false);
    }

    private static readonly Color DeadCharacterTint = new Color(0.45f, 0.45f, 0.45f, 1f);

    // ---- Yum Heart: corazón de vida azul mientras el jugador tiene "prevenir la próxima instancia de daño" ----
    private SpriteRenderer _heartRenderer;
    private Sprite _heartNormalSprite;
    private static Sprite s_heartBlueSprite;

    private void HandleDamageShieldChanged(PlayerData p, CardData monster, bool on)
    {
        if (p == null || p != boundPlayer) return;
        ApplyHeartShieldVisual(on);
    }

    private void ApplyHeartShieldVisual(bool on)
    {
        if (_heartRenderer == null && healthText3D != null && healthText3D.transform.parent != null)
        {
            foreach (var sr in healthText3D.transform.parent.GetComponentsInChildren<SpriteRenderer>(true))
            {
                if (sr.sprite != null && sr.sprite.name.IndexOf("Heart", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _heartRenderer = sr;
                    _heartNormalSprite = sr.sprite;
                    break;
                }
            }
        }
        if (_heartRenderer == null) return;
        if (s_heartBlueSprite == null) s_heartBlueSprite = Resources.Load<Sprite>("Elementos/Icon_Large_HeartFull_WhiteOutline_Blue");
        if (on && s_heartBlueSprite != null) _heartRenderer.sprite = s_heartBlueSprite;
        else if (_heartNormalSprite != null) _heartRenderer.sprite = _heartNormalSprite;
    }

    /// <summary>
    /// Un jugador a 0 de vida se queda así (no se cura solo) hasta el próximo final de turno
    /// (ver GameManager.ProcessEndTurnEffects) — la regla oficial no lo revive de inmediato al
    /// pagar la penalización de muerte. Esta carta atenuada es la única señal visual de que
    /// sigue "muerto"/incapacitado hasta entonces.
    /// </summary>
    private void UpdateDeadStateVisual()
    {
        if (characterCardRenderer == null || boundPlayer == null) return;
        characterCardRenderer.DOKill();
        characterCardRenderer.color = boundPlayer.health <= 0 ? DeadCharacterTint : Color.white;
    }

    // Los tweens de la carta de personaje usan IDs propios: antes giro (habilidad gastada) y sacudida
    // (daño) se mataban entre sí con transform.DOKill() — una carta girada de lado que recibía daño
    // quedaba a medio girar o descentrada, porque la sacudida cortada no restauraba su posición.
    private string CharShakeId => "charShake_" + GetInstanceID();
    private string CharRotId => "charRot_" + GetInstanceID();
    private Vector3 _charShakeBasePos;

    private void PlayDamageAnimation()
    {
        if (characterCardRenderer == null) return;

        var t = characterCardRenderer.transform;
        // Si ya había una sacudida en curso, volver a la posición base antes de empezar otra
        if (DOTween.IsTweening(CharShakeId))
        {
            DOTween.Kill(CharShakeId);
            t.localPosition = _charShakeBasePos;
        }
        _charShakeBasePos = t.localPosition;
        t.DOShakePosition(0.3f, strength: new Vector3(0.12f, 0.06f, 0f), vibrato: 20, randomness: 90)
            .SetId(CharShakeId)
            .OnKill(() => { if (t != null) t.localPosition = _charShakeBasePos; });

        characterCardRenderer.DOKill();
        Color originalColor = characterCardRenderer.color;
        Sequence flash = DOTween.Sequence();
        flash.Append(characterCardRenderer.DOColor(new Color(1f, 0.3f, 0.3f, originalColor.a), 0.1f));
        flash.Append(characterCardRenderer.DOColor(originalColor, 0.25f));
    }

    private void HandleCoinsChanged(PlayerData player, int newCoins)
    {
        if (!IsMyPlayer(player)) return;
        UpdateStats();
    }

    private void HandleAttackChanged(PlayerData player, int newAttack)
    {
        if (!IsMyPlayer(player)) return;
        UpdateStats();
    }

    private void HandleSoulCollected(PlayerData player, CardData soul)
    {
        if (!IsMyPlayer(player)) return;
        UpdateSoulsUI(pulse:true);
    }

    private void HandleCardDrawn(PlayerData player, CardData card)
    {
        if (!IsMyPlayer(player)) return;
        RefreshHandFanNextFrame();
    }

    private bool _fanRefreshQueued;
    /// <summary>Refresca el abanico un frame después: el vuelo de la carta arranca en el mismo fotograma que el evento y hay que contarlo antes de dibujar.</summary>
    private void RefreshHandFanNextFrame()
    {
        if (_fanRefreshQueued || !isActiveAndEnabled) { if (!isActiveAndEnabled) RefreshHandFan(); return; }
        _fanRefreshQueued = true;
        StartCoroutine(RefreshHandFanRoutine());
    }

    private System.Collections.IEnumerator RefreshHandFanRoutine()
    {
        yield return null;
        _fanRefreshQueued = false;
        RefreshHandFan();
    }

    /// <summary>Tesoros (no eternos) y Trinkets (Loot que se volvió objeto) se muestran en la fila de objetos.</summary>
    // Orden de llegada de los objetos al tablero: los nuevos se agregan al final (activos y pasivos mezclados),
    // así las animaciones de robar/ganar/comprar terminan donde realmente aparece la carta.
    private readonly List<CardData> _itemOrder = new List<CardData>();

    public List<CardData> OrderedBoardItems()
    {
        var current = new List<CardData>();
        if (boundPlayer != null)
        {
            if (boundPlayer.activeItems != null) foreach (var it in boundPlayer.activeItems) if (it != null && IsBoardItem(it) && !current.Contains(it)) current.Add(it);
            if (boundPlayer.passiveItems != null) foreach (var it in boundPlayer.passiveItems) if (it != null && IsBoardItem(it) && !current.Contains(it)) current.Add(it);
        }
        _itemOrder.RemoveAll(c => c == null || !current.Contains(c));
        foreach (var c in current) if (!_itemOrder.Contains(c)) _itemOrder.Add(c);
        return new List<CardData>(_itemOrder);
    }

    private static bool IsBoardItem(CardData item)
    {
        if (item == null || item.isEternal) return false;
        return item.cardType == CardType.Treasure || (item.cardType == CardType.Loot && !item.isSingleUse);
    }

    private void HandleItemsChanged(PlayerData player)
    {
        if (!IsMyPlayer(player)) return;
        RefreshItems();
    }

    private static Sprite s_spentXSprite;
    private static Sprite GetSpentXSprite()
    {
        if (s_spentXSprite != null) return s_spentXSprite;
        const int n = 64;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color[n * n];
        Vector2 a1 = new Vector2(10f, 10f), b1 = new Vector2(54f, 54f), a2 = new Vector2(10f, 54f), b2 = new Vector2(54f, 10f);
        const float stroke = 6.5f, outline = 2.5f;
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float d = Mathf.Min(DistToSegment(p, a1, b1), DistToSegment(p, a2, b2));
                float fill = Mathf.Clamp01(stroke * 0.5f + 0.5f - d);
                float edge = Mathf.Clamp01(stroke * 0.5f + outline + 0.5f - d);
                var c = Color.Lerp(new Color(0.12f, 0f, 0f, edge), new Color(0.92f, 0.08f, 0.08f, 1f), fill);
                c.a = Mathf.Max(edge, fill);
                px[y * n + x] = c;
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        s_spentXSprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
        return s_spentXSprite;
    }

    private static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
        return Vector2.Distance(p, a + ab * t);
    }

    /// <summary>X roja sobre el objeto cuando su efecto de "una vez por turno" ya se usó (se quita al empezar el turno de su dueño).</summary>
    private void EnsureSpentMark(GameObject itemGO, CardData item)
    {
        if (itemGO == null) return;
        var existing = itemGO.transform.Find("SpentX");
        bool show = item != null && item.triggerSpent;
        if (!show)
        {
            if (existing != null) existing.gameObject.SetActive(false);
            return;
        }
        var cardSR = itemGO.GetComponent<SpriteRenderer>();
        SpriteRenderer xr;
        if (existing != null) xr = existing.GetComponent<SpriteRenderer>();
        else
        {
            var go = new GameObject("SpentX");
            go.transform.SetParent(itemGO.transform, false);
            xr = go.AddComponent<SpriteRenderer>();
            xr.sprite = GetSpentXSprite();
        }
        xr.gameObject.SetActive(true);
        if (cardSR != null && cardSR.sprite != null)
        {
            Vector2 size = cardSR.sprite.bounds.size;
            float target = Mathf.Min(size.x, size.y) * 0.8f;
            float s = target / Mathf.Max(0.0001f, xr.sprite.bounds.size.x);
            xr.transform.localScale = new Vector3(s, s, 1f);
            xr.sortingLayerID = cardSR.sortingLayerID;
            xr.sortingOrder = cardSR.sortingOrder + 20;
        }
        xr.transform.localPosition = Vector3.zero;
    }

    private void HandleCardPlayed(PlayerData player, CardData card)
    {
        if (!IsMyPlayer(player)) return;
        RefreshItems();
        // Ítems eternos (D6, Blood Lust, etc.) viven en eternalItemRenderer, no en
        // itemsContainer — sin esto, activar/tapear uno no se veía hasta el próximo
        // ForceRefreshItems() (recarga de turno).
        UpdateEternalItem();
        RefreshHandFan();
    }

    private void HandleCardDiscarded(PlayerData player, CardData card)
    {
        if (!IsMyPlayer(player)) return;
        RefreshHandFan();
    }

    // Cambios de contadores que no pasan por un tapeo/destapado completo (ej: The Bone gastando
    // contadores en una habilidad PaidActive) igual necesitan refrescar el badge del tablero.
    // La habilidad del personaje (loot extra / responder fuera de turno) gastada = carta de personaje girada 90°.
    private void HandleLootStateChanged(PlayerData player)
    {
        if (IsMyPlayer(player)) UpdateStatusBadges();
        if (!IsMyPlayer(player) || characterCardRenderer == null) return;
        var t = characterCardRenderer.transform;
        DOTween.Kill(CharRotId); // solo el giro anterior; la sacudida de daño sigue su curso
        t.DOLocalRotate(new Vector3(0f, 0f, player.characterAbilityReady ? 0f : 90f), 0.35f).SetEase(Ease.InOutSine).SetId(CharRotId);
    }

    private void HandleItemCountersChanged(PlayerData player, CardData item)
    {
        if (!IsMyPlayer(player)) return;
        RefreshItems();
        UpdateEternalItem();
    }

    // Prototipo de red: la mano de OTRO jugador se sincroniza solo por conteo (nunca se ve
    // su contenido), así que ese camino no pasa por OnCardDrawn/OnCardDiscarded — sin este
    // handler, el abanico de mini-cartas de los demás jugadores nunca se actualizaba.
    private void HandleHandCountChanged(PlayerData player)
    {
        if (!IsMyPlayer(player)) return;
        RefreshHandFanNextFrame();
    }

    // Actualización de elementos
    private void UpdateCharacterCard()
{
    if (characterCardRenderer == null) return;
    // Mientras este jugador todavía no confirmó su elección real (o no llegó la reasignación
    // del servidor), no mostrar el valor por defecto de PlayerData.character (Isaac) — eso se
    // veía como si ya hubiera elegido cuando en realidad los demás seguían esperando.
    if (boundPlayer != null && !boundPlayer.hasChosenCharacter)
    {
        characterCardRenderer.enabled = false;
        return;
    }
    if (boundCharSO != null && boundCharSO.characterCardFront != null)
    {
        characterCardRenderer.enabled = true;
        characterCardRenderer.sprite = boundCharSO.characterCardFront;
        characterCardRenderer.color = Color.white;

        // Asegurar collider y preview por click para la carta de personaje
        var go = characterCardRenderer.gameObject;
        var col = go.GetComponent<BoxCollider2D>();
        if (col == null) col = go.AddComponent<BoxCollider2D>();
        var preview = go.GetComponent<PlayerItemPreview>();
        if (preview == null) preview = go.AddComponent<PlayerItemPreview>();
        preview.Initialize(boundCharSO.characterCardFront);
        preview.characterOwner = boundPlayer;

        // === Asegurar WorldTargetable para permitir que cartas de loot (ej: bombas) apunten a jugadores ===
        // Usamos WorldTargetable porque el personaje vive en world-space con SpriteRenderer, no en UI.
        var worldTarget = go.GetComponent<WorldTargetable>();
        if (worldTarget == null) worldTarget = go.AddComponent<WorldTargetable>();
        worldTarget.targetType = TargetType.Player;
        worldTarget.playerIndex = boundPlayer != null ? boundPlayer.playerId : -1;
        // Ajustar collider al sprite (WorldTargetable ya lo hace en Awake/OnValidate, pero forzamos si se añadió ahora)
        var wtCollider = go.GetComponent<BoxCollider2D>();
        if (wtCollider != null && characterCardRenderer.sprite != null)
        {
            // Nada extra necesario aquí porque WorldTargetable.FitColliderToSprite() se ejecutará.
        }
    }
    else
    {
        characterCardRenderer.enabled = false;
    }
}

    /// <summary>
    /// Crea (si no existe) y actualiza un badge de texto world-space con la cantidad de
    /// contadores de 'item', como hijo de 'itemGO'. Visible para TODOS los jugadores (no solo
    /// el dueño) porque vive directamente sobre la carta en el tablero, no en un popup. Se llama
    /// tanto para ítems normales (RefreshItems, en itemsContainer) como para el ítem eterno
    /// (UpdateEternalItem, que vive en eternalItemRenderer aparte). Si item es null o no tiene
    /// contadores, oculta el badge existente (si lo hay) en vez de crear uno para nada.
    /// </summary>
    private void EnsureCounterBadge(GameObject itemGO, CardData item)
    {
        if (itemGO == null) return;
        var existing = itemGO.transform.Find("CounterBadge");

        if (item == null || !item.ShowsCounterBadge)
        {
            if (existing != null) existing.gameObject.SetActive(false);
            return;
        }

        TextMeshPro badge = existing != null ? existing.GetComponent<TextMeshPro>() : null;
        if (badge == null)
        {
            var badgeGO = new GameObject("CounterBadge");
            badgeGO.transform.SetParent(itemGO.transform, false);
            badge = badgeGO.AddComponent<TextMeshPro>();
            badge.alignment = TextAlignmentOptions.Center;
            badge.color = Color.white;
            badge.fontStyle = FontStyles.Bold;
            badge.rectTransform.sizeDelta = new Vector2(10f, 10f);
            badgeGO.AddComponent<CounterBadgeKeepUpright>();

            // Contorno negro: se configura directo sobre la instancia del material (los setters
            // outlineColor/outlineWidth no lo activaban de forma fiable en un TMP creado por código).
            var mat = badge.fontMaterial; // instancia propia, no toca el material compartido
            mat.EnableKeyword(ShaderUtilities.Keyword_Outline);
            mat.SetColor(ShaderUtilities.ID_OutlineColor, Color.black);
            mat.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.35f);
            mat.SetFloat(ShaderUtilities.ID_OutlineSoftness, 0f);
            badge.UpdateMeshPadding();

            // Círculo verde semitransparente de fondo (sprite generado por código, sin archivo).
            var circleGO = new GameObject("Circle");
            circleGO.transform.SetParent(badgeGO.transform, false);
            var circleSR = circleGO.AddComponent<SpriteRenderer>();
            circleSR.sprite = GetCounterCircleSprite();
            circleSR.color = new Color(0.1f, 0.75f, 0.25f, 0.7f);
        }
        var circleTr = badge.transform.Find("Circle");

        // Tamaño/posición/rotación en MEDIDAS DE MUNDO, recalculados en cada refresh: el
        // ítem puede tener escala arbitraria (itemCardScale, prefab del eterno) y estar
        // rotado 90° cuando está tapeado — un offset/tamaño en unidades locales dejaba el
        // texto diminuto, gigante o fuera de cámara.
        var sr = itemGO.GetComponent<SpriteRenderer>();
        Vector3 ls = itemGO.transform.lossyScale;
        float cardW = 1f, cardH = 1.4f;
        if (sr != null && sr.sprite != null)
        {
            cardW = sr.sprite.bounds.size.x * Mathf.Abs(ls.x);
            cardH = sr.sprite.bounds.size.y * Mathf.Abs(ls.y);
        }
        var bt = badge.transform;
        bt.rotation = Quaternion.identity; // siempre derecho, aunque la carta esté tapeada
        bt.localScale = new Vector3(
            ls.x != 0f ? 1f / Mathf.Abs(ls.x) : 1f,
            ls.y != 0f ? 1f / Mathf.Abs(ls.y) : 1f,
            ls.z != 0f ? 1f / Mathf.Abs(ls.z) : 1f);
        // Centrado en el centro REAL de la carta (bounds en mundo): funciona igual vertical u
        // horizontal (tapeada), sin depender del pivot del sprite.
        float diameter = Mathf.Min(cardW, cardH) * 0.5f;
        badge.fontSize = Mathf.Max(2f, diameter * 7f);
        Vector3 center = sr != null ? sr.bounds.center : itemGO.transform.position;
        bt.position = new Vector3(center.x, center.y, itemGO.transform.position.z - 0.5f);

        if (circleTr != null)
        {
            // bt ya está en escala 1 mundo => localScale del círculo = diámetro en mundo.
            circleTr.localScale = new Vector3(diameter, diameter, 1f);
            circleTr.localPosition = new Vector3(0f, 0f, 0.01f);
            var circleSR = circleTr.GetComponent<SpriteRenderer>();
            if (circleSR != null && sr != null)
            {
                circleSR.sortingLayerID = sr.sortingLayerID;
                circleSR.sortingOrder = sr.sortingOrder + 19;
            }
        }

        var badgeRenderer = badge.GetComponent<Renderer>();
        if (badgeRenderer != null && sr != null)
        {
            badgeRenderer.sortingLayerID = sr.sortingLayerID;
            badgeRenderer.sortingOrder = sr.sortingOrder + 20;
        }

        badge.text = item.counters.ToString();
        badge.gameObject.SetActive(true);
    }

    // ---- Volteo suave al tapear/recargar un objeto ----
    // El giro lo maneja un componente (TapRotationDriver) que cada frame acerca la carta al ángulo que le toca según
    // item.isReady: no depende de tweens (nada puede matarlos a medias) y se corrige solo aunque no llegue ningún refresh.
    // RefreshItems recrea los objetos, así que el último ángulo mostrado se guarda por carta para continuar desde ahí.
    private readonly Dictionary<CardData, float> _tapAngles = new Dictionary<CardData, float>();

    private void ApplyTapRotation(Transform t, CardData item)
    {
        if (t == null || item == null) return;
        DOTween.Kill(t.gameObject); // por si quedó un giro antiguo basado en tween
        float target = item.isReady ? 0f : 90f;
        if (!_tapAngles.TryGetValue(item, out var start)) start = target;
        var driver = t.GetComponent<TapRotationDriver>();
        if (driver == null) driver = t.gameObject.AddComponent<TapRotationDriver>();
        driver.Bind(item, start, a => _tapAngles[item] = a);
    }

    private static Sprite s_counterCircleSprite;

    /// <summary>Círculo blanco antialiased de 1 unidad de diámetro (se tiñe con SpriteRenderer.color).</summary>
    internal static Sprite GetCounterCircleSprite()
    {
        if (s_counterCircleSprite != null) return s_counterCircleSprite;
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        float r = size * 0.5f;
        var px = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                float a = Mathf.Clamp01(r - d); // borde suave de ~1px
                px[y * size + x] = new Color(1f, 1f, 1f, a);
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        s_counterCircleSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        return s_counterCircleSprite;
    }

    /// <summary>Glitch: mientras su eterno está transformado en otro objeto, la carta del tablero se ve constantemente glitcheada.</summary>
    private void UpdateGlitchLoop()
    {
        if (eternalItemRenderer == null) return;
        var pv = eternalItemRenderer.GetComponent<PlayerItemPreview>();
        bool on = eternalItemRenderer.enabled && pv != null && pv.Card != null && pv.Card.IsGlitchCopy;
        GlitchFx.SetLooping(eternalItemRenderer, on);
    }

    private void UpdateEternalItem()
    {
        if (eternalItemRenderer == null) return;
        if (boundPlayer != null && !boundPlayer.hasChosenCharacter)
        {
            eternalItemRenderer.enabled = false;
            return;
        }
        var firstEternal = (boundCharSO != null && boundCharSO.eternalItems != null && boundCharSO.eternalItems.Count > 0)
            ? boundCharSO.eternalItems[0]
            : null;
        // Eden: su eterno es el objeto que eligió, que no está en el personaje sino en sus objetos del jugador
        CardData edenRuntime = null;
        if (firstEternal == null && boundPlayer != null)
            edenRuntime = boundPlayer.activeItems.Find(c => c != null && c.isEternal) ?? boundPlayer.passiveItems.Find(c => c != null && c.isEternal);
        Sprite eternalSprite = firstEternal != null ? firstEternal.frontSprite : null;
        string eternalName = firstEternal != null ? firstEternal.cardName : null;
        if (edenRuntime != null)
        {
            eternalSprite = edenRuntime.frontSprite;
            if (eternalSprite == null && !string.IsNullOrEmpty(edenRuntime.frontSpritePath)) eternalSprite = Resources.Load<Sprite>(edenRuntime.frontSpritePath);
            if (eternalSprite == null && edenRuntime.sourceScriptableObject != null) eternalSprite = edenRuntime.sourceScriptableObject.frontSprite;
            eternalName = edenRuntime.cardName;
        }
        if (eternalSprite != null)
        {
            eternalItemRenderer.enabled = true;
            eternalItemRenderer.sprite = eternalSprite;
            eternalItemRenderer.color = Color.white;

            // Buscar la instancia REAL en juego (con isReady/estado mutable) que
            // GrantCharacterEternals agregó a activeItems/passiveItems — firstEternal de arriba
            // es solo el CardDataSO de diseño del personaje, desconectado del runtime. Sin esto,
            // el ítem eterno se mostraba (sprite) pero el botón "Usar" nunca podía activarlo:
            // el PlayerItemPreview solo tenía un Sprite, sin CardData ni dueño.
            CardData runtimeEternal = null;
            if (boundPlayer != null)
            {
                // Glitch: mientras copia otro objeto cambia de nombre; se reconoce por su nombre original
                System.Predicate<CardData> isMine = c => c != null && c.isEternal && (c.cardName == eternalName || (c.copyOriginal != null && c.copyOriginal.cardName == eternalName));
                runtimeEternal = boundPlayer.activeItems.Find(isMine) ?? boundPlayer.passiveItems.Find(isMine);
                if (runtimeEternal != null && runtimeEternal.copyOriginal != null && runtimeEternal.frontSprite != null)
                    eternalItemRenderer.sprite = runtimeEternal.frontSprite; // se ve el objeto copiado
            }

            var go = eternalItemRenderer.gameObject;
            var col = go.GetComponent<BoxCollider2D>();
            if (col == null) col = go.AddComponent<BoxCollider2D>();
            var preview = go.GetComponent<PlayerItemPreview>();
            if (preview == null) preview = go.AddComponent<PlayerItemPreview>();
            if (runtimeEternal != null)
            {
                preview.Initialize(runtimeEternal, boundPlayer);
                // Mismo criterio que los objetos normales en itemsContainer: volteado 90° si
                // está tapeado (isReady == false).
                ApplyTapRotation(go.transform, runtimeEternal);
                EnsureCounterBadge(go, runtimeEternal);
            }
            else
            {
                preview.Initialize(eternalSprite);
                var oldDrv = go.GetComponent<TapRotationDriver>(); if (oldDrv != null) { oldDrv.enabled = false; Destroy(oldDrv); }
                go.transform.localRotation = Quaternion.identity;
                EnsureCounterBadge(go, null);
            }
        }
        else
        {
            eternalItemRenderer.enabled = false;
            EnsureCounterBadge(eternalItemRenderer.gameObject, null);
        }
    }

    private void AttachPlayerTargetable(GameObject go)
    {
        if (go == null || boundPlayer == null) return;
        var t = go.GetComponent<Targetable>();
        if (t == null) t = go.AddComponent<Targetable>();
        t.targetType = TargetType.Player;
        // En este proyecto playerId == índice
        t.playerIndex = boundPlayer.playerId;
    }

private void UpdatePlayerName()
{
    if (playerNameText3D != null && boundPlayer != null)
    {
        playerNameText3D.text = boundPlayer.playerName;
        UpdateNameTurnColor();
    }
}

private static readonly Color TurnNameColor = new Color(1f, 0.85f, 0.1f, 1f);

private void HandleTurnChangedForNameColor(int playerIndex) { UpdateNameTurnColor(); UpdateDeadStateVisual(); UpdateStatusBadges(); }
private void HandlePhaseChangedForNameColor(GamePhase phase) { UpdateNameTurnColor(); UpdateDeadStateVisual(); UpdateStatusBadges(); }

/// <summary>Nombre en amarillo si es el turno de este jugador, blanco si no.</summary>
private void UpdateNameTurnColor()
{
    if (playerNameText3D == null || boundPlayer == null || GameManager.Instance == null) return;
    var current = GameManager.Instance.GetCurrentPlayer();
    bool isTurn = current != null && current.playerId == boundPlayer.playerId;
    playerNameText3D.color = isTurn ? TurnNameColor : Color.white;
}

private void UpdateStats()
{
    if (boundPlayer == null) return;
    // Igual que el personaje/ítem eterno: mientras este jugador no eligió de verdad, no mostrar
    // los valores de PlayerData (vida/monedas/ataque por defecto de la clase) como si ya fueran
    // los reales — eso es lo que se veía como "el host empieza con 50 monedas" antes de que el
    // servidor terminara de aplicar la selección de personaje real.
    if (!boundPlayer.hasChosenCharacter)
    {
        if (healthText3D != null) healthText3D.text = "";
        if (coinsText3D != null) coinsText3D.text = "";
        if (attackText3D != null) attackText3D.text = "";
        UpdateSoulsUI();
        return;
    }
    if (healthText3D != null) healthText3D.text = $"{boundPlayer.health}/{Mathf.Max(1, boundPlayer.maxHealth)}";
    if (coinsText3D != null) coinsText3D.text = boundPlayer.coins.ToString();
    if (attackText3D != null) attackText3D.text = boundPlayer.attackDamage.ToString();
    UpdateSoulsUI();
}

    private void UpdateSoulsUI(bool pulse = false)
{
    if (soulsText3D == null && soulsIconRenderer == null) return;
    if (boundPlayer == null || GameManager.Instance == null) return;
    if (!boundPlayer.hasChosenCharacter)
    {
        if (soulsText3D != null) soulsText3D.text = "";
        return;
    }

    EnsureSoulsClickable();
    int currentSouls = boundPlayer.souls;
    int soulsToWin = GameManager.Instance.GetSoulsToWin();
    if (soulsText3D != null)
        soulsText3D.text = $"{currentSouls}/{soulsToWin}";
    // Mantener el icono siempre visible (comentado: soulsIconRenderer.enabled = currentSouls > 0;)
    if (pulse && soulsIconRenderer != null)
    {
        var t = soulsIconRenderer.transform;
        t.DOKill(complete: true);
        var baseScale = t.localScale;
        t.localScale = baseScale;
        t.DOPunchScale(Vector3.one * 0.12f, 0.18f, 10, 0.9f);
    }
}



    private bool _soulsClickReady;

    /// <summary>El icono de almas (mundo) abre el menú vertical con las cartas que dieron cada alma.</summary>
    private void EnsureSoulsClickable()
    {
        if (_soulsClickReady || soulsIconRenderer == null || soulsIconRenderer.sprite == null) return;
        _soulsClickReady = true;
        var go = soulsIconRenderer.gameObject;
        var col = go.GetComponent<BoxCollider2D>();
        if (col == null) col = go.AddComponent<BoxCollider2D>();
        col.size = soulsIconRenderer.sprite.bounds.size * 1.2f;
        col.offset = soulsIconRenderer.sprite.bounds.center;
        var click = go.GetComponent<SoulsIconClick>();
        if (click == null) click = go.AddComponent<SoulsIconClick>();
        click.display = this;
    }

    internal PlayerData BoundPlayerForSouls => boundPlayer;

    private Vector2 GetPrefabCardLocalSize()
    {
        if (itemCardPrefab == null) return new Vector2(1f, 1.4f);
        var sr = itemCardPrefab.GetComponent<SpriteRenderer>();
        if (sr != null && sr.sprite != null)
        {
            var spriteBounds = sr.sprite.bounds;
            var prefabScale = itemCardPrefab.transform.localScale;
            return new Vector2(spriteBounds.size.x * prefabScale.x, spriteBounds.size.y * prefabScale.y);
        }
        return new Vector2(1f, 1.4f);
    }

    private void RefreshItems()
{
    // Si el refresh está suprimido (durante animación de compra), ignorar
    if (suppressItemRefresh)
    {
        return;
    }
    
    foreach (var go in spawnedItems)
        if (go != null) Destroy(go);
    spawnedItems.Clear();

    if (itemsContainer == null)
    {
        Debug.LogWarning($"[PlayerBoardDisplay] itemsContainer es NULL");
        return;
    }
    if (itemCardPrefab == null)
    {
        Debug.LogWarning($"[PlayerBoardDisplay] itemCardPrefab es NULL");
        return;
    }
    if (boundPlayer == null)
    {
        Debug.LogWarning($"[PlayerBoardDisplay] boundPlayer es NULL");
        return;
    }

    // Mostrar tesoros (activos + pasivos) en el orden en que se consiguieron
    List<CardData> treasures = OrderedBoardItems();


    int count = treasures.Count;
    if (maxItemsPerRow <= 0) maxItemsPerRow = 5;
    
    // ORDEN DE TESOROS CORRECTO:
    // LADO DERECHO (BottomRight/TopRight): Primera carta cerca del personaje (X=0), siguientes hacia la IZQUIERDA (X-)
    //   → Visual: De DERECHA a IZQUIERDA (primer tesoro más a la derecha)
    // LADO IZQUIERDO (BottomLeft/TopLeft): Primera carta cerca del personaje (X=0), siguientes hacia la DERECHA (X+)
    //   → Visual: De IZQUIERDA a DERECHA (primer tesoro más a la izquierda)
    
    bool isLeftSide = (currentCorner == Corner.TopLeft || currentCorner == Corner.BottomLeft);
    bool isTopSide = (currentCorner == Corner.TopLeft || currentCorner == Corner.TopRight);
    
    // Dirección horizontal: izquierda va hacia derecha (+), derecha va hacia izquierda (-)
    float xDir = isLeftSide ? 1f : -1f;
    
    // Dirección vertical: bottom va hacia arriba (+), top va hacia abajo (-)
    float yDir = isTopSide ? -1f : 1f;
    
    // Medir tamaño del prefab en unidades locales del container
    Vector2 cardSizeLocal = GetPrefabCardLocalSize();
    // Con muchos objetos se achican para caber en el espacio de una fila completa (no invaden el tablero)
    ComputeItemLayout(count, cardSizeLocal, out int perRow, out float fit);
    int totalRows = Mathf.CeilToInt(count / (float)perRow);

    float accumulatedY = 0f;
    int globalIndex = 0;
    for (int row = 0; row < totalRows; row++)
    {
        int itemsInRow = Mathf.Min(perRow, count - globalIndex);
        if (itemsInRow <= 0) break;

        float horizStep = (cardSizeLocal.x + itemSpacing) * fit;
        float rowHeight = cardSizeLocal.y * fit;
        float scaledRowSpacing = rowSpacing * fit;

        for (int col = 0; col < itemsInRow; col++)
        {
            var treasure = treasures[globalIndex++];
            
            // Primera carta a itemsStartGap del eterno, siguientes se alejan según xDir
            // (el primer tesoro se corre la mitad de lo que se achica, para que siga pegado al eterno)
            float x = (itemsStartGap - cardSizeLocal.x * (1f - fit) * 0.5f + col * horizStep) * xDir;
            float y = (accumulatedY - cardSizeLocal.y * (1f - fit) * 0.5f) * yDir;

            
            var go = Instantiate(itemCardPrefab, itemsContainer);
            go.transform.localPosition = new Vector3(x, y, 0f);

            // Aplicar escala configurada
            go.transform.localScale = Vector3.one * itemCardScale * fit;

            // Objetos activos "gastados" (isReady == false) se muestran volteados 90° hasta
            // que se recarguen (inicio del turno del dueño, o antes por algún efecto).
            ApplyTapRotation(go.transform, treasure);

            var sr = go.GetComponent<SpriteRenderer>();
            if (sr == null) sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = treasure.frontSprite;
            sr.color = GameManager.BoardItemColor(treasure); // Modeling Clay: sus copias se ven con tono marrón
            
            // Verificar sorting layer para asegurar visibilidad
            if (characterCardRenderer != null)
            {
                sr.sortingLayerID = characterCardRenderer.sortingLayerID;
                sr.sortingOrder = characterCardRenderer.sortingOrder;
            }
            
            // Agregar collider para detectar mouse hover
            var collider = go.GetComponent<BoxCollider2D>();
            if (collider == null) collider = go.AddComponent<BoxCollider2D>();
            
            // Agregar componente de preview
            var previewComponent = go.GetComponent<PlayerItemPreview>();
            if (previewComponent == null) previewComponent = go.AddComponent<PlayerItemPreview>();
            previewComponent.Initialize(treasure, boundPlayer);
            EnsureCounterBadge(go, treasure);
            EnsureSpentMark(go, treasure);
            if (IsArriving(treasure)) // todavía volando hacia acá: su lugar queda reservado pero vacío
            {
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                collider.enabled = false;
            }

            // Treasure instantiated
            
            spawnedItems.Add(go);
        }
        accumulatedY += rowHeight + scaledRowSpacing;
    }
    // Un refresh en medio de la selección de descarte por muerte (p.ej. otro evento cualquiera
    // forzando ForceRefreshItems) recrea los sprites en blanco — reaplicar el resaltado si seguía activo.
    if (itemsHighlightedForDiscard) SetItemsHighlighted(true);
    // Selección de objetos en curso: las cartas recreadas vuelven a ser elegibles (al frame siguiente, cuando las viejas ya se destruyeron)
    if (isActiveAndEnabled) StartCoroutine(ReapplyItemPickerNextFrame());
}

    /// <summary>Transform de la carta de 'item' en este tablero (null si no está a la vista).</summary>
    public Transform GetItemTransform(CardData item)
    {
        if (item == null) return null;
        foreach (var pv in GetComponentsInChildren<PlayerItemPreview>(false))
            if (pv != null && ReferenceEquals(pv.Card, item)) return pv.transform;
        return null;
    }

    /// <summary>Un objeto de este jugador entra en la cadena (↷/$ o su efecto pasivo): destello sobre su carta para que todos vean cuál fue.</summary>
    private void HandleChainLinkFx(ChainLink l, int position)
    {
        if (l == null || l.card == null || boundPlayer == null || l.owner != boundPlayer) return;
        if (l.kind != ChainLinkKind.ItemAbility && l.kind != ChainLinkKind.Trigger) return;
        var t = l.card.cardId == GameManager.CharacterCardId && characterCardRenderer != null ? characterCardRenderer.transform : GetItemTransform(l.card); // The Capricious: su carta de personaje
        if (t == null) // en los clientes la carta del eslabón es otra instancia: buscar por id
            foreach (var pv in GetComponentsInChildren<PlayerItemPreview>(false))
                if (pv != null && pv.Card != null && pv.Card.cardId == l.card.cardId) { t = pv.transform; break; }
        if (t != null) BoardFx.Burst(t, l.kind == ChainLinkKind.Trigger ? BoardFx.TriggerColor : BoardFx.ActivateColor);
    }

    /// <summary>Saltito ligero de la carta de 'item' (Bum-Bo! recibe una moneda).</summary>
    public void HopItem(CardData item)
    {
        var t = GetItemTransform(item);
        if (t == null) return;
        string id = "hop_" + t.GetInstanceID();
        DOTween.Complete(id); // el salto anterior termina en su sitio: la carta no se desplaza con saltos seguidos
        float worldH = 0.12f;
        var sr = t.GetComponentInChildren<SpriteRenderer>();
        if (sr != null) worldH = sr.bounds.size.y * 0.08f;
        Vector3 localUp = t.parent != null ? t.parent.InverseTransformVector(Vector3.up * worldH) : Vector3.up * worldH;
        t.DOPunchPosition(localUp, 0.2f, 1, 0f).SetId(id).SetLink(t.gameObject);
    }

    private System.Collections.IEnumerator ReapplyItemPickerNextFrame()
    {
        yield return null;
        ItemBoardPicker.ReapplyIfActive();
    }

    /// <summary>
    /// Distribución de 'count' tesoros dentro del espacio de UNA fila de maxItemsPerRow a tamaño completo: elige cuántas filas usar
    /// para que las cartas queden lo más grandes posible ('fit' = escala relativa, 1 = tamaño normal).
    /// </summary>
    private void ComputeItemLayout(int count, Vector2 card, out int perRow, out float fit)
    {
        int full = Mathf.Max(1, maxItemsPerRow);
        perRow = full; fit = 1f;
        if (count <= full || card.x <= 0f || card.y <= 0f) return;
        float maxW = full * card.x + (full - 1) * itemSpacing;
        // Hasta 2 filas completas (10 objetos): 2 filas de 'full' a tamaño normal. Con más, se agregan columnas
        // (siguen siendo 2 filas) y solo entonces se achican para caber a lo ancho.
        const int rows = 2;
        int cols = count <= full * rows ? full : Mathf.CeilToInt(count / (float)rows);
        perRow = cols;
        float sw = maxW / (cols * card.x + (cols - 1) * itemSpacing);
        fit = Mathf.Max(0.3f, Mathf.Min(1f, sw));
    }

    /// <summary>
    /// Calcula la posición world-space donde aparecerá el próximo item a agregar
    /// </summary>
    public Vector3 GetNextItemWorldPosition()
    {
        return GetItemWorldPositionAtIndex(-1); // -1 = próximo item
    }

    /// <summary>
    /// Calcula la posición world-space de un item en un índice específico
    /// </summary>
    /// <param name="index">Índice del item. Si es -1, calcula la posición del próximo item a agregar</param>
    public Vector3 GetItemWorldPositionAtIndex(int index)
    {
        if (itemsContainer == null || boundPlayer == null)
            return itemsContainer != null ? itemsContainer.position : Vector3.zero;

        // Contar cuántos items actuales hay (mismo orden que RefreshItems)
        List<CardData> treasures = OrderedBoardItems();

        // Si index es -1, usar el próximo índice (conteo actual)
        // Si index >= 0, usar ese índice
        int targetIndex = (index == -1) ? treasures.Count : index;
        
        if (maxItemsPerRow <= 0) maxItemsPerRow = 5;

        Vector2 cardSizeLocal = GetPrefabCardLocalSize();
        ComputeItemLayout(Mathf.Max(treasures.Count, targetIndex + 1), cardSizeLocal, out int perRow, out float fit);

        // Calcular fila y columna
        int row = targetIndex / perRow;
        int col = targetIndex % perRow;

        // Direcciones según corner
        bool isLeftSide = (currentCorner == Corner.TopLeft || currentCorner == Corner.BottomLeft);
        bool isTopSide = (currentCorner == Corner.TopLeft || currentCorner == Corner.TopRight);
        float xDir = isLeftSide ? 1f : -1f;
        float yDir = isTopSide ? -1f : 1f;

        // Calcular posición local
        float horizStep = (cardSizeLocal.x + itemSpacing) * fit;
        float rowHeight = cardSizeLocal.y * fit;
        float scaledRowSpacing = rowSpacing * fit;

        float x = (itemsStartGap - cardSizeLocal.x * (1f - fit) * 0.5f + col * horizStep) * xDir;
        float y = (row * (rowHeight + scaledRowSpacing) - cardSizeLocal.y * (1f - fit) * 0.5f) * yDir;

        // Convertir a world position
        Vector3 localPos = new Vector3(x, y, 0f);
        Vector3 worldPos = itemsContainer.TransformPoint(localPos);

        return worldPos;
    }

    /// <summary>
    /// Calcula la posición del último item agregado (útil cuando la compra ya se realizó)
    /// </summary>
    public Vector3 GetLastItemWorldPosition()
    {
        if (itemsContainer == null || boundPlayer == null)
            return itemsContainer != null ? itemsContainer.position : Vector3.zero;

        // Contar items actuales en el MISMO ORDEN que RefreshItems
        int itemCount = OrderedBoardItems().Count;

        // El último item está en el índice (itemCount - 1)
        int lastIndex = Mathf.Max(0, itemCount - 1);
        return GetItemWorldPositionAtIndex(lastIndex);
    }

    /// <summary>
    /// Suprime el refresh automático de items (para animaciones de compra)
    /// </summary>
    public void SuppressItemRefresh(bool suppress)
    {
        suppressItemRefresh = suppress;
    }

    // Objetos que todavía vienen volando (revelado de tesoro): ocupan su lugar en el tablero pero no se ven hasta que llegan
    private readonly List<CardData> _arrivingItems = new List<CardData>();

    public void MarkItemArriving(CardData item, bool arriving)
    {
        if (item == null) return;
        int i = _arrivingItems.FindIndex(c => ReferenceEquals(c, item));
        if (arriving) { if (i < 0) _arrivingItems.Add(item); }
        else if (i >= 0) _arrivingItems.RemoveAt(i);
    }

    private bool IsArriving(CardData item) => _arrivingItems.Exists(c => ReferenceEquals(c, item));

    /// <summary>Posición en el mundo donde queda 'item' en este tablero (si no está, la del último objeto).</summary>
    public Vector3 GetItemWorldPosition(CardData item)
    {
        var list = OrderedBoardItems();
        int i = list.FindIndex(c => ReferenceEquals(c, item));
        return i >= 0 ? GetItemWorldPositionAtIndex(i) : GetLastItemWorldPosition();
    }

    /// <summary>
    /// Fuerza un refresh de items ignorando el flag de supresión
    /// </summary>
    public void ForceRefreshItems()
    {
        bool wasSuppressed = suppressItemRefresh;
        suppressItemRefresh = false;
        RefreshItems();
        // El objeto eterno vive en un renderer aparte (no en itemsContainer) — sin esto, se
        // desincronizaba de isReady cada vez que algo forzaba un refresh de items (recarga de
        // inicio/fin de turno, etc.).
        UpdateEternalItem();
    }

    private static readonly Color ItemDiscardHighlightColor = new Color(1f, 0.85f, 0.35f, 1f);
    private const float ItemHighlightScaleMultiplier = 1.1f;
    private const float ItemHighlightPulseScale = 1.08f;
    private const float ItemHighlightPulseDuration = 0.6f;
    private bool itemsHighlightedForDiscard = false;

    /// <summary>
    /// Resalta (tinte + pulso, mismo criterio que WorldTargetable.Highlight con las bombas)
    /// todos los objetos mostrados en itemsContainer — usado durante la selección de descarte
    /// por penalización de muerte, que antes solo cambiaba el color sin ningún movimiento,
    /// dando una señal mucho más débil que el resaltado de objetivos de una bomba.
    /// Todos los items que se muestran acá ya son válidos (RefreshItems solo pinta tesoros no
    /// eternos), así que no hace falta filtrar cuáles resaltar.
    /// </summary>
    public void SetItemsHighlighted(bool on)
    {
        itemsHighlightedForDiscard = on;
        foreach (var go in spawnedItems)
        {
            if (go == null) continue;
            var sr = go.GetComponent<SpriteRenderer>();
            var t = go.transform;
            var ipRest = go.GetComponent<PlayerItemPreview>();
            // Tamaño normal del objeto (no el actual: podía estar a medio hover y el resaltado lo dejaba más grande para siempre)
            Vector3 baseScale = ipRest != null ? ipRest.RestScale : t.localScale;
            t.DOKill();
            if (on)
            {
                if (sr != null) sr.color = ItemDiscardHighlightColor;
                t.DOScale(baseScale * ItemHighlightScaleMultiplier, 0.2f).SetEase(Ease.OutQuad);
                t.DOScale(baseScale * ItemHighlightScaleMultiplier * ItemHighlightPulseScale, ItemHighlightPulseDuration)
                    .SetEase(Ease.InOutSine)
                    .SetLoops(-1, LoopType.Yoyo);
            }
            else
            {
                var ip = go.GetComponent<PlayerItemPreview>();
                if (sr != null) sr.color = GameManager.BoardItemColor(ip != null ? ip.Card : null);
                t.DOScale(baseScale, 0.15f).SetEase(Ease.OutQuad); // antes se quedaba con el tamaño del pulso en el que se cortó
            }
        }
    }

    private void RefreshHandFan()
{
    foreach (var go in spawnedHandCards)
        if (go != null) Destroy(go);
    spawnedHandCards.Clear();

    // El nombre del jugador siempre por ENCIMA del abanico de cartas (antes el abanico lo tapaba)
    if (playerNameText3D != null && characterCardRenderer != null)
    {
        var nameRenderer = playerNameText3D.GetComponent<Renderer>();
        if (nameRenderer != null)
        {
            nameRenderer.sortingLayerID = characterCardRenderer.sortingLayerID;
            nameRenderer.sortingOrder = characterCardRenderer.sortingOrder + 60;
        }
    }

    if (handFanContainer == null || handCardPrefab == null || boundPlayer == null) return;

    int handCount = boundPlayer.hand != null ? boundPlayer.hand.Count : 0;
    // las cartas que aún van volando desde el mazo no cuentan hasta aterrizar
    if (GameManager.Instance != null) handCount = Mathf.Max(0, handCount - GameManager.Instance.LootInFlightTo(boundPlayer.playerId));
    if (handCount == 0) return;

    for (int i = 0; i < handCount; i++)
    {
        var go = Instantiate(handCardPrefab, handFanContainer);
        float offset = (i - (handCount - 1) * 0.5f) * handCardSpacing;
        go.transform.localPosition = new Vector3(offset, 0f, 0f);
        go.transform.localScale = new Vector3(handCardSize.x, handCardSize.y, 1f);
        float rotation = (i - (handCount - 1) * 0.5f) * handCardRotationStep;
        float dir = (currentCorner == Corner.BottomLeft || currentCorner == Corner.BottomRight) ? -1f : 1f;
        go.transform.localRotation = Quaternion.Euler(0f, 0f, rotation * dir);
        // Orden de render tipo "escalera": la carta más a la derecha (mayor i) queda arriba
        var sr = go.GetComponent<SpriteRenderer>();
        if (sr == null) sr = go.AddComponent<SpriteRenderer>();
        if (characterCardRenderer != null)
        {
            sr.sortingLayerID = characterCardRenderer.sortingLayerID;
            sr.sortingOrder = characterCardRenderer.sortingOrder + 10 + i;
        }
        else
        {
            sr.sortingOrder = 10 + i;
        }
        // Pequeño offset en Z para reforzar orden de selección de colliders
        go.transform.localPosition += new Vector3(0f, 0f, -0.001f * i);
        spawnedHandCards.Add(go);
    }
}

    public void SetOrientation(Corner corner)
    {
        currentCorner = corner;
        ApplyWorldSpaceLayout();
    }

    /// <summary>
    /// Aplica el layout world-space según la esquina asignada.
    /// Si autoLayout está desactivado pero repositionByCorner activo, reposiciona elementos según la esquina manteniendo distancias relativas.
    /// Si autoLayout está activo, calcula posiciones absolutas según offsets configurados.
    /// </summary>
    private void ApplyWorldSpaceLayout()
    {
        // Reposicionar en X según la esquina (izquierda/derecha) y en Y para abanicos (arriba/abajo)
        bool isLeftSide = (currentCorner == Corner.TopLeft || currentCorner == Corner.BottomLeft);
        bool isTopSide = (currentCorner == Corner.TopLeft || currentCorner == Corner.TopRight);
        float flipX = isLeftSide ? -1f : 1f; // izquierda = X negativo, derecha = X positivo
        float flipY = isTopSide ? -1f : 1f; // arriba = Y negativo, abajo = Y positivo


        if (!repositionByCorner) return;

        // Aplicar flip sobre las posiciones ORIGINALES del prefab
        
        // Elementos principales
        if (characterCardRenderer != null)
        {
            characterCardRenderer.transform.localPosition = new Vector3(originalCharacterPos.x * flipX, originalCharacterPos.y, originalCharacterPos.z);
        }
        if (eternalItemRenderer != null)
        {
            eternalItemRenderer.transform.localPosition = new Vector3(originalEternalPos.x * flipX, originalEternalPos.y, originalEternalPos.z);
        }
        if (playerNameText3D != null)
        {
            // Aplicar flip X base
            float baseX = originalNamePos.x * flipX;
            
            // Si está en el lado izquierdo Y el pivot está configurado para derecha (X=1),
            // necesitamos compensar moviendo el texto hacia la derecha
            var nameRect = playerNameText3D.GetComponent<RectTransform>();
            if (nameRect != null && isLeftSide)
            {
                // Si el pivot está en 1 (derecha), el texto se extiende completamente a la izquierda
                // Al voltear con flipX, necesitamos mover el texto hacia la derecha
                float pivotX = nameRect.pivot.x;
                if (pivotX > 0.5f) // Pivot en derecha
                {
                    // Compensar con el ancho multiplicado por el factor ajustable
                    baseX += (nameRectWidth * nameRect.localScale.x * nameOffsetMultiplier);
                }
            }
            
            playerNameText3D.transform.localPosition = new Vector3(baseX, originalNamePos.y, originalNamePos.z);
        }
        
        // Stats Container: mover TODO EL CONTENEDOR en X (todos los stats se mueven juntos)
        if (statsContainer != null)
        {
            statsContainer.localPosition = new Vector3(originalStatsContainerPos.x * flipX, originalStatsContainerPos.y, originalStatsContainerPos.z);
        }
        
        // Items container: se mueve en X
        if (itemsContainer != null)
        {
            itemsContainer.localPosition = new Vector3(originalItemsContainerPos.x * flipX, originalItemsContainerPos.y, originalItemsContainerPos.z);
        }
        
        // Hand fan container: se mueve en X según izq/der Y en Y según top/bottom
        if (handFanContainer != null)
        {
            handFanContainer.localPosition = new Vector3(originalHandFanPos.x * flipX, originalHandFanPos.y * flipY, originalHandFanPos.z);
        }
        
        // Configurar alineación de textos según el lado
        // Alinear solo el nombre del jugador según el lado
        if (playerNameText3D != null)
        {
            playerNameText3D.horizontalAlignment = isLeftSide 
                ? TMPro.HorizontalAlignmentOptions.Left 
                : TMPro.HorizontalAlignmentOptions.Right;
        }
    }

    // === Métodos de soporte para animación de monedas (world-space) ===
    /// <summary>
    /// Devuelve el Transform world-space que representa el icono de monedas.
    /// Se usa para convertir su posición a coordenadas locales del layer UI que hace la animación.
    /// </summary>
    public Transform GetCoinsWorldTransform()
    {
        if (coinsIconRenderer != null) return coinsIconRenderer.transform;
        if (coinsText3D != null) return coinsText3D.transform;
        return transform; // fallback al root del board
    }

    /// <summary>
    /// Sprite de la moneda para usar en la animación (icono asignado al jugador).
    /// </summary>
    public Sprite GetCoinSprite()
    {
        return coinsIconRenderer != null ? coinsIconRenderer.sprite : null;
    }

    /// <summary>
    /// Pequeño "pop" sobre el icono de monedas al recibir una moneda (feedback).
    /// </summary>
    public void PulseCoins()
    {
        Transform t = GetCoinsWorldTransform();
        if (t == null) return;
        t.DOKill(complete: true);
        var baseScale = t.localScale;
        t.localScale = baseScale;
        t.DOPunchScale(Vector3.one * 0.12f, 0.18f, 10, 0.9f);
    }









    /// <summary>
    /// Asegura y configura un CardPreviewTarget sobre un objeto dado.
    /// Usa la prioridad: CardData > CardDataSO > Sprite.
    /// </summary>
    private void AttachPreviewTarget(GameObject go, CardDataSO so, Sprite sprite, CardData data)
    {
        if (go == null) return;
        var target = go.GetComponent<CardPreviewTarget>();
        if (target == null) target = go.AddComponent<CardPreviewTarget>();
        target.cardData = data;
        target.cardDataSO = (data == null) ? so : null; // si hay data, no usamos SO
        target.spriteOverride = (data == null && so == null) ? sprite : null;
        target.showOnHover = false; // solo click, no hover
        target.showOnClick = true;
        target.preferLargePreview = true; // usar SIEMPRE la preview grande a la izquierda
        target.hoverScaleEnabled = true;
        // Offset por orientación del borde (levemente hacia el centro de la mesa)
        switch (currentCorner)
        {
            case Corner.TopLeft:
                target.worldOffset = new Vector3(0.12f, -0.12f, 0f);
                break;
            case Corner.TopRight:
                target.worldOffset = new Vector3(-0.12f, -0.12f, 0f);
                break;
            case Corner.BottomLeft:
                target.worldOffset = new Vector3(0.12f, 0.12f, 0f);
                break;
            case Corner.BottomRight:
            default:
                target.worldOffset = new Vector3(-0.12f, 0.12f, 0f);
                break;
        }
    }






}

/// <summary>
/// Mantiene el badge de contadores siempre derecho en mundo aunque la carta padre gire (volteo de
/// tapeado/recarga): sin esto, el número quedaba rotado 90° tras recargarse el objeto.
/// </summary>
public class CounterBadgeKeepUpright : MonoBehaviour
{
    private void LateUpdate()
    {
        transform.rotation = Quaternion.identity;
    }
}

/// <summary>Clic en el icono de almas de un jugador (tablero): abre/cierra el visor vertical de las cartas que le dieron almas.</summary>
public class CurseIconClick : MonoBehaviour
{
    public PlayerBoardDisplay display;

    private void OnMouseUpAsButton()
    {
        if (display == null || DiscardBrowserUI.Instance == null) return;
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) return;
        if (PanelMinimizeUtil.IsPointerOverBlockingPanel()) return;
        var p = display.BoundPlayerForSouls;
        if (p != null) DiscardBrowserUI.Instance.ToggleCurses(p);
    }
}

public class SoulsIconClick : MonoBehaviour
{
    public PlayerBoardDisplay display;

    private void OnMouseUpAsButton()
    {
        if (display == null || DiscardBrowserUI.Instance == null) return;
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) return;
        if (PanelMinimizeUtil.IsPointerOverBlockingPanel()) return;
        var p = display.BoundPlayerForSouls;
        if (p != null) DiscardBrowserUI.Instance.ToggleSouls(p);
    }
}
