using UnityEngine;
using TMPro;
using DG.Tweening;
using System;

/// <summary>
/// Muestra un banner centrado con el texto "Turno de <Jugador>"
/// con un pequeño efecto de zoom y desvanecimiento al inicio del turno.
/// 
/// Colócalo en un objeto dentro del Canvas con:
/// - CanvasGroup (para fade)
/// - TextMeshProUGUI (texto centrado)
/// </summary>
[DisallowMultipleComponent]
public class TurnAnnouncerUI : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private TextMeshProUGUI turnText;         // Texto centrado
    [SerializeField] private CanvasGroup canvasGroup;           // Para fade in/out
    [SerializeField] private RectTransform container;           // RectTransform del banner (para escala)

    [Header("Appearance")]
    [SerializeField] private string messageFormat = "Turno de {0}";
    [SerializeField] private float fadeInDuration = 0.25f;
    [SerializeField] private float punchDuration = 0.25f;
    [SerializeField] private float holdDuration = 0.9f;
    [SerializeField] private float fadeOutDuration = 0.45f;
    [SerializeField] private float startScale = 0.85f;          // Escala al aparecer
    [SerializeField] private float punchScale = 1.12f;          // Pico de escala (pequeño zoom)
    [SerializeField] private float fadeOutScale = 1.15f;         // Escala final al desvanecer (zoom out)

    [Header("Behavior")]
    [SerializeField] private bool playOnGameStart = true;       // Reproduce al arrancar juego (primer turno)

    private Sequence currentSeq;
    private bool subscribed = false;
    private GameManager cachedGM = null;
    
    // Eventos para notificar inicio y fin de la animación
    public event Action OnAnimationStarted;
    public event Action OnAnimationComplete;

    private void Reset()
    {
        // Intentar autocompletar referencias en el editor
        container = GetComponent<RectTransform>();
        canvasGroup = GetComponent<CanvasGroup>();
        if (turnText == null)
            turnText = GetComponentInChildren<TextMeshProUGUI>();
    }

    private void Awake()
    {
        // Debug.Log("[TurnAnnouncerUI] Awake llamado");
        if (container == null) container = GetComponent<RectTransform>();
        if (canvasGroup == null) canvasGroup = GetComponent<CanvasGroup>();

        // Sin el texto de ejemplo de la escena ("Turno de Jugador1"): si algo muestra el banner antes del primer anuncio, no se ve un nombre falso
        if (turnText != null) turnText.text = "";

        // Estado inicial oculto
        if (canvasGroup != null)
        {
            canvasGroup.alpha = 0f;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
            // Debug.Log("[TurnAnnouncerUI] CanvasGroup configurado (alpha=0)");
        }
        if (container != null)
        {
            container.localScale = Vector3.one;
            // Debug.Log("[TurnAnnouncerUI] Container configurado (scale=1)");
        }
    }

    private void OnEnable()
    {
        // Debug.Log("[TurnAnnouncerUI] OnEnable llamado");
        TrySubscribe();
    }

    private void Start()
    {
        // Debug.Log("[TurnAnnouncerUI] Start llamado");
        // Debug.Log($"[TurnAnnouncerUI] turnText asignado: {turnText != null}");
        // Debug.Log($"[TurnAnnouncerUI] canvasGroup asignado: {canvasGroup != null}");
        // Debug.Log($"[TurnAnnouncerUI] container asignado: {container != null}");
        
        // Intentar suscribirse si aún no fue posible en OnEnable (por orden de ejecución)
        TrySubscribe();

        // Anunciar el primer turno en cuanto el GameManager esté listo
        if (playOnGameStart)
        {
            // Debug.Log("[TurnAnnouncerUI] playOnGameStart = true, iniciando AnnounceWhenReady...");
            StartCoroutine(AnnounceWhenReady());
        }
    }

    private void OnDisable()
    {
        TryUnsubscribe();
        KillSequence();
    }

    private void Update()
    {
        // Cubrir el caso en que GameManager.Instance se inicializa después
        // o cambia entre escenas
        if (!subscribed || cachedGM != GameManager.Instance)
        {
            TryUnsubscribe();
            TrySubscribe();
        }
    }

    private void HandlePlayerTurnChanged(int playerIndex)
    {
        // Debug.Log($"[TurnAnnouncerUI] ===== HandlePlayerTurnChanged RECIBIDO: playerIndex = {playerIndex} =====");
        var gm = GameManager.Instance;
        if (gm == null)
        {
            Debug.LogError("[TurnAnnouncerUI] GameManager.Instance es NULL en HandlePlayerTurnChanged!");
            return;
        }

        var player = gm.GetPlayer(playerIndex);
        if (player == null)
        {
            Debug.LogWarning($"[TurnAnnouncerUI] No se encontró jugador en índice {playerIndex}");
            return;
        }

        // Debug.Log($"[TurnAnnouncerUI] Mostrando anuncio para: {player.playerName}");
        string msg = string.Format(messageFormat, player.playerName);
        PlayMessage(msg);
    }

    /// <summary>
    /// Reproduce la animación del banner con el mensaje indicado.
    /// </summary>
    public void PlayMessage(string message)
    {
        // Debug.Log($"[TurnAnnouncerUI] PlayMessage llamado: '{message}'");
        
        if (turnText == null || canvasGroup == null || container == null)
        {
            Debug.LogError("[TurnAnnouncerUI] Faltan referencias! turnText, canvasGroup o container son NULL. Asigna en el Inspector.");
            Debug.LogError($"[TurnAnnouncerUI] turnText: {turnText != null}, canvasGroup: {canvasGroup != null}, container: {container != null}");
            return;
        }

        turnText.text = message;
        BringToFront();
        SetBand(false); // el banner de turno va sin franja
        // Debug.Log($"[TurnAnnouncerUI] Texto configurado: '{turnText.text}'");

        KillSequence();

        // Estado inicial antes de animar
        canvasGroup.alpha = 0f;
        container.localScale = Vector3.one * startScale;
        // Debug.Log($"[TurnAnnouncerUI] Estado inicial: alpha=0, scale={startScale}");

        // Secuencia con DOTween
        currentSeq = DOTween.Sequence();
        currentSeq.SetUpdate(true); // asegurar que corre aunque Time.timeScale cambie

        // Notificar inicio
        // Debug.Log("[TurnAnnouncerUI] OnAnimationStarted invocado");
        OnAnimationStarted?.Invoke();

        // Fade in + pequeño zoom (overshoot)
        currentSeq.Append(canvasGroup.DOFade(1f, fadeInDuration).SetEase(Ease.OutQuad));
        currentSeq.Join(container.DOScale(punchScale, punchDuration).SetEase(Ease.OutBack));

        // Suavizar a escala 1
        currentSeq.Append(container.DOScale(1f, 0.18f).SetEase(Ease.OutQuad));

        // Mantener visible
        currentSeq.AppendInterval(holdDuration);

        // Fade out + zoom out simultáneo
        currentSeq.Append(canvasGroup.DOFade(0f, fadeOutDuration).SetEase(Ease.InQuad));
        currentSeq.Join(container.DOScale(fadeOutScale, fadeOutDuration).SetEase(Ease.InQuad));
        
        // Callback al terminar la secuencia completa
        currentSeq.OnComplete(() =>
        {
            // Debug.Log("[TurnAnnouncerUI] Animación completada, OnAnimationComplete invocado");
            OnAnimationComplete?.Invoke();
        });

        // Debug.Log("[TurnAnnouncerUI] Iniciando secuencia DOTween...");
        currentSeq.Play();
    }

    /// <summary>
    /// Muestra un mensaje persistente (no se oculta automáticamente). Llamar a HideMessage() para cerrarlo.
    /// Útil para flujos de selección (p.ej., "Descarta una carta").
    /// </summary>
    public void ShowPersistentMessage(string message)
    {
        if (turnText == null || canvasGroup == null || container == null)
        {
            Debug.LogError("[TurnAnnouncerUI] Faltan referencias para ShowPersistentMessage");
            return;
        }

        KillSequence();
        turnText.text = message;
        BringToFront();
        SetBand(true); // avisos de espera: sobre una franja negra para que se lean encima de cualquier carta
        // Preparar estado visible
        canvasGroup.DOKill();
        container.DOKill();
        container.localScale = Vector3.one; // sin punch ni auto-animación
        canvasGroup.alpha = 0f;
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;
        canvasGroup.DOFade(1f, fadeInDuration).SetEase(Ease.OutQuad).SetUpdate(true);
        // Notificar como "iniciado" para pausar temporizador, etc.
        OnAnimationStarted?.Invoke();
    }

    /// <summary>
    /// Oculta el mensaje persistente (si está visible).
    /// </summary>
    public void HideMessage()
    {
        if (canvasGroup == null || container == null) return;
        KillSequence();
        canvasGroup.DOKill();
        container.DOKill();
        canvasGroup.DOFade(0f, fadeOutDuration).SetEase(Ease.InQuad).SetUpdate(true)
            .OnComplete(() =>
            {
                OnAnimationComplete?.Invoke();
            });
    }

    private UnityEngine.UI.Image _band;

    /// <summary>Franja negra semitransparente de lado a lado detrás del texto (como los demás avisos de espera).</summary>
    private void SetBand(bool on)
    {
        if (turnText == null) return;
        if (!on) { if (_band != null) _band.gameObject.SetActive(false); return; }
        var parent = turnText.transform.parent;
        if (parent == null) return;
        if (_band == null)
        {
            var go = new GameObject("WaitBand", typeof(RectTransform), typeof(CanvasRenderer), typeof(UnityEngine.UI.Image));
            go.transform.SetParent(parent, false);
            _band = go.GetComponent<UnityEngine.UI.Image>();
            _band.color = new Color(0f, 0f, 0f, 0.72f);
            _band.raycastTarget = false;
            var rt = _band.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        }
        _band.gameObject.SetActive(true);
        _band.transform.SetSiblingIndex(turnText.transform.GetSiblingIndex()); // justo detrás del texto
        turnText.ForceMeshUpdate();
        var tr = turnText.rectTransform;
        var band = _band.rectTransform;
        Vector3 center = tr.TransformPoint(turnText.textBounds.size.y > 0.01f ? turnText.textBounds.center : (Vector3)tr.rect.center);
        band.position = center;
        float h = (turnText.textBounds.size.y > 0.01f ? turnText.textBounds.size.y : turnText.fontSize) + 36f;
        band.sizeDelta = new Vector2(8000f, h);
    }

    /// <summary>El aviso va por encima de cualquier otro panel (p.ej. "Resolviendo la cadena...") para que nunca quede tapado ni mezclado con otro texto.</summary>
    private void BringToFront()
    {
        if (container == null) return;
        var cv = container.GetComponent<Canvas>();
        if (cv == null) cv = container.gameObject.AddComponent<Canvas>();
        cv.overrideSorting = true;
        cv.sortingOrder = 900;
    }

    private void KillSequence()
    {
        if (currentSeq != null && currentSeq.IsActive())
        {
            currentSeq.Kill();
            currentSeq = null;
        }
    }

    private void TrySubscribe()
    {
        if (subscribed)
        {
            return;
        }
        var gm = GameManager.Instance;
        if (gm == null)
        {
            // GameManager aún no existe (orden de inicialización). Reintentar más tarde sin advertencias.
            return;
        }
        gm.OnPlayerTurnChanged += HandlePlayerTurnChanged;
        cachedGM = gm;
        subscribed = true;
    }

    private void TryUnsubscribe()
    {
        if (!subscribed) return;
        if (cachedGM != null)
        {
            cachedGM.OnPlayerTurnChanged -= HandlePlayerTurnChanged;
        }
        subscribed = false;
        cachedGM = null;
    }

    private System.Collections.IEnumerator AnnounceWhenReady()
    {
        // Debug.Log("[TurnAnnouncerUI] AnnounceWhenReady iniciado...");
        // Esperar hasta que GameManager indique que están listos los anuncios (tras setup/selección)
        while (true)
        {
            var gm = GameManager.Instance;
            if (gm != null)
            {
                // No anunciar hasta que el GameManager indique que el setup terminó
                if (gm.IsReadyForTurnAnnouncements)
                {
                    var p = gm.GetCurrentPlayer();
                    if (p != null)
                    {
                        // El evento OnPlayerTurnChanged disparará el mensaje; salir sin forzar PlayMessage para evitar duplicado
                        // Debug.Log("[TurnAnnouncerUI] Setup listo; esperando evento de turno para anunciar");
                        yield break;
                    }
                }
                // Aún no listo para anunciar (probablemente en selección de personajes)
            }
            yield return null;
        }
    }
}
