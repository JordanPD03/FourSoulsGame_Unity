using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using DG.Tweening;

/// <summary>
/// Anima monedas "volando" hacia el icono de monedas del jugador que las gana.
/// Crea imágenes temporales que se mueven rápidamente en secuencia y al llegar pulsan el icono destino.
/// </summary>
public class CoinGainAnimator : MonoBehaviour
{
    public static CoinGainAnimator Instance { get; private set; }

    [Header("Layer de Animación (Canvas)")]
    [Tooltip("Capa/RectTransform bajo la cual se instancian las monedas voladoras. Si está vacío, intentará usar GameManager.animationLayer o el Canvas principal.")]
    public RectTransform animationLayer;

    [Header("Apariencia de Moneda")]
    [Tooltip("Tamaño de cada moneda visual en UI.")]
    public Vector2 coinSize = new Vector2(28f, 28f);
    [Tooltip("Color multiplicador opcional para las monedas.")]
    public Color coinTint = Color.white;

    [Header("Tiempo y Secuencia")]
    [Tooltip("Duración del vuelo de cada moneda (segundos)")]
    public float flyDuration = 0.25f;
    [Tooltip("Retraso entre cada moneda para la secuencia (segundos)")]
    public float spawnInterval = 0.06f;
    [Tooltip("Máximo de monedas visuales a mostrar (para cantidades grandes)")]
    public int maxVisualCoins = 8;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private RectTransform ResolveAnimationLayer()
    {
        if (animationLayer != null) return animationLayer;
        if (GameManager.Instance != null)
        {
            var layer = GameManager.Instance.GetAnimationLayerRect();
            if (layer != null) return layer;
        }
        // fallback: primer Canvas en la escena
        var canvas = FindFirstObjectByType<Canvas>();
        return canvas != null ? canvas.transform as RectTransform : null;
    }

    /// <summary>
    /// Dispara la animación de monedas hacia el icono de monedas del jugador.
    /// </summary>
    /// <param name="player">Jugador que recibe las monedas</param>
    /// <param name="amount">Cantidad ganada</param>
    /// <param name="startScreenPos">Posición inicial en pantalla (opcional). Si es null, parte del centro del layer.</param>
    /// <summary>Empieza una animación de ganancia de monedas (GameAudioHooks: el sonido pospuesto suena ahora).</summary>
    public static event Action<PlayerData, int> CoinGainStarted;

    public void PlayCoinGain(PlayerData player, int amount, Vector2? startScreenPos = null)
    {
        if (player == null || amount <= 0) return;
        CoinGainStarted?.Invoke(player, amount);
        if (UIRegistry.Instance == null) return;

        RectTransform layer = ResolveAnimationLayer();
        if (layer == null) return;

        // Determinar destino: primero intentar Board (world-space), luego HUD legacy
        RectTransform targetRect = null;
        Transform worldTarget = null;
        Sprite coinSprite = null;
        PlayerBoardDisplay board = null;
        PlayerStatsUI stats = null;

        if (UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out board) && board != null)
        {
            worldTarget = board.GetCoinsWorldTransform();
            coinSprite = board.GetCoinSprite();
        }
        else if (UIRegistry.Instance.TryGetPlayerStats(player.playerId, out stats) && stats != null && stats.coinsIcon != null)
        {
            targetRect = stats.coinsIcon.rectTransform;
            coinSprite = stats.coinsIcon.sprite;
        }

        // Convertir target a posición local del layer
        Vector2 targetLocal;
        if (board != null)
        {
            if (!TryGetWorldPointInLayer(worldTarget, layer, out targetLocal))
                return;
        }
        else
        {
            if (targetRect == null) return;
            if (!TryGetIconCenterInLayer(targetRect, layer, out targetLocal))
                return;
        }

        // Posición inicial (pantalla → layer local)
        Vector2 startLocal;
        if (startScreenPos.HasValue)
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, startScreenPos.Value, layer.GetComponentInParent<Canvas>()?.worldCamera, out startLocal))
                startLocal = Vector2.zero;
        }
        else
        {
            startLocal = Vector2.zero; // centro del layer
        }

        int visuals = Mathf.Clamp(amount, 1, Mathf.Max(1, maxVisualCoins));
        if (board != null)
            StartCoroutine(PlaySequenceBoard(board, layer, startLocal, targetLocal, visuals, coinSprite));
        else if (stats != null)
            StartCoroutine(PlaySequenceStats(stats, layer, startLocal, targetLocal, visuals, coinSprite));
    }

    /// <summary>
    /// Bum-Bo!: las monedas vuelan desde el centro de la mesa hacia la CARTA del objeto en el tablero del jugador;
    /// la carta da un saltito con cada moneda que llega.
    /// </summary>
    public void PlayCoinsToItem(PlayerData player, CardData item, int amount)
    {
        if (player == null || item == null || amount <= 0 || UIRegistry.Instance == null) return;
        if (!UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out var board) || board == null) return;
        RectTransform layer = ResolveAnimationLayer();
        if (layer == null) return;
        StartCoroutine(PlayCoinsToItemRoutine(board, item, layer, Mathf.Clamp(amount, 1, 12), board.GetCoinSprite()));
    }

    private IEnumerator PlayCoinsToItemRoutine(PlayerBoardDisplay board, CardData item, RectTransform layer, int visuals, Sprite coinSprite)
    {
        yield return null; // el tablero se redibujó en este mismo frame: esperar a que exista la carta nueva
        for (int i = 0; i < visuals; i++)
        {
            var target = board != null ? board.GetItemTransform(item) : null;
            if (target == null || !TryGetWorldPointInLayer(target, layer, out var targetLocal)) yield break;
            SpawnAndFlyOneCommon(layer, Vector2.zero, targetLocal, coinSprite, onArrive: () => { if (board != null) board.HopItem(item); });
            yield return new WaitForSeconds(Mathf.Max(0.09f, spawnInterval));
        }
    }

    /// <summary>
    /// Moneda(s) perdida(s): vuelan desde el icono de monedas del jugador hacia 'endScreenPos'
    /// (p.ej. el mazo/descarte de Loot). Inverso de PlayCoinGain; no pulsa el icono al llegar.
    /// </summary>
    public void PlayCoinLoss(PlayerData player, int amount, Vector2? endScreenPos = null)
    {
        if (player == null || amount <= 0 || UIRegistry.Instance == null) return;
        RectTransform layer = ResolveAnimationLayer();
        if (layer == null) return;

        Vector2 startLocal = Vector2.zero;
        Sprite coinSprite = null;
        if (UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out var board) && board != null)
        {
            coinSprite = board.GetCoinSprite();
            if (!TryGetWorldPointInLayer(board.GetCoinsWorldTransform(), layer, out startLocal)) return;
        }
        else if (UIRegistry.Instance.TryGetPlayerStats(player.playerId, out var stats) && stats != null && stats.coinsIcon != null)
        {
            coinSprite = stats.coinsIcon.sprite;
            if (!TryGetIconCenterInLayer(stats.coinsIcon.rectTransform, layer, out startLocal)) return;
        }
        else return;

        Vector2 endLocal = Vector2.zero;
        if (endScreenPos.HasValue)
        {
            var canvas = layer.GetComponentInParent<Canvas>();
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, endScreenPos.Value, canvas != null ? canvas.worldCamera : null, out endLocal))
                endLocal = Vector2.zero;
        }

        int visuals = Mathf.Clamp(amount, 1, Mathf.Max(1, maxVisualCoins));
        StartCoroutine(PlayLossSequence(layer, startLocal, endLocal, visuals, coinSprite));
    }

    private IEnumerator PlayLossSequence(RectTransform layer, Vector2 startLocal, Vector2 endLocal, int visuals, Sprite coinSprite)
    {
        for (int i = 0; i < visuals; i++)
        {
            SpawnAndFlyOneCommon(layer, startLocal, endLocal, coinSprite, null);
            if (spawnInterval > 0f) yield return new WaitForSeconds(spawnInterval);
        }
    }

    private IEnumerator PlaySequenceStats(PlayerStatsUI stats, RectTransform layer, Vector2 startLocal, Vector2 targetLocal, int visuals, Sprite coinSprite)
    {
        // Evitar doble pulso por evento: que PlayerStatsUI no pulse en HandleCoinsChanged inmediatamente
        stats.SuppressNextCoinsPulse();

        for (int i = 0; i < visuals; i++)
        {
            bool isLast = i == visuals - 1;
            SpawnAndFlyOneCommon(layer, startLocal, targetLocal, coinSprite, onArrive: isLast ? (Action)stats.PulseCoinsIcon : null);
            if (spawnInterval > 0f)
                yield return new WaitForSeconds(spawnInterval);
        }
    }

    private IEnumerator PlaySequenceBoard(PlayerBoardDisplay board, RectTransform layer, Vector2 startLocal, Vector2 targetLocal, int visuals, Sprite coinSprite)
    {
        for (int i = 0; i < visuals; i++)
        {
            bool isLast = i == visuals - 1;
            SpawnAndFlyOneCommon(layer, startLocal, targetLocal, coinSprite, onArrive: isLast ? (Action)board.PulseCoins : null);
            if (spawnInterval > 0f)
                yield return new WaitForSeconds(spawnInterval);
        }
    }

    private void SpawnAndFlyOneCommon(RectTransform layer, Vector2 startLocal, Vector2 targetLocal, Sprite coinSprite, Action onArrive)
    {
        var go = new GameObject("FlyingCoin", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
        var rt = go.GetComponent<RectTransform>();
        rt.SetParent(layer, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = coinSize;
        rt.anchoredPosition = startLocal + (Vector2)UnityEngine.Random.insideUnitCircle * 14f;

        var img = go.GetComponent<Image>();
        // Usar el sprite del icono de monedas si está asignado para coherencia visual
        img.sprite = coinSprite;
        img.color = coinTint;
        img.raycastTarget = false;

        var cg = go.GetComponent<CanvasGroup>();
        cg.alpha = 0f;

        // Pequeño fade-in y vuelo
        Sequence seq = DOTween.Sequence();
        seq.Append(cg.DOFade(1f, 0.08f));
        seq.Join(rt.DOScale(1.0f, 0.08f).From(0.6f));
        seq.Append(rt.DOAnchorPos(targetLocal, flyDuration).SetEase(Ease.OutQuad));
        // Al llegar, pequeño pop + fade out y destruir
        seq.AppendCallback(() =>
        {
            onArrive?.Invoke();
        });
        seq.Append(rt.DOPunchScale(Vector3.one * 0.12f, 0.12f, 8, 0.8f));
        seq.Join(cg.DOFade(0f, 0.12f).SetDelay(0.02f));
        seq.OnComplete(() =>
        {
            if (go != null) Destroy(go);
        });
    }

    private bool TryGetIconCenterInLayer(RectTransform icon, RectTransform layer, out Vector2 local)
    {
        local = Vector2.zero;
        if (icon == null || layer == null) return false;

        var canvas = layer.GetComponentInParent<Canvas>();
        Camera cam = canvas != null ? canvas.worldCamera : null;
        Vector3 world = icon.TransformPoint(icon.rect.center);
        Vector2 screen = RectTransformUtility.WorldToScreenPoint(cam, world);
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, screen, cam, out local);
    }

    private bool TryGetWorldPointInLayer(Transform worldTarget, RectTransform layer, out Vector2 local)
    {
        local = Vector2.zero;
        if (worldTarget == null || layer == null) return false;

        var canvas = layer.GetComponentInParent<Canvas>();
        Camera cam = canvas != null ? canvas.worldCamera : Camera.main;
        Vector3 world = worldTarget.position;
        Vector2 screen = RectTransformUtility.WorldToScreenPoint(cam, world);
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, screen, cam, out local);
    }
}
