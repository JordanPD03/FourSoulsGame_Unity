using UnityEngine;
using UnityEngine.UI;
using TMPro;
using DG.Tweening;

/// <summary>
/// Muestra un temporizador de turno (mm:ss) y un icono de reloj.
/// Se sincroniza con el GameManager (eventos OnTurnTimerUpdated y cambio de turno).
/// </summary>
[DisallowMultipleComponent]
public class TurnTimerUI : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private TextMeshProUGUI timerText;
    [SerializeField] private Image clockImage;

    [Header("Appearance")]
    [SerializeField] private Color normalColor = Color.white;
    [SerializeField] private Color warningColor = new Color(1f, 0.35f, 0.35f); // rojo suave
    [SerializeField] private int warningThresholdSeconds = 30; // Cambiar color cuando quede poco tiempo

    [Header("Behavior")]
    [SerializeField] private bool hideWhenNoTimer = false;

    [Header("External Mode (Optional)")]
    [Tooltip("Cuando está activo, este componente ignora el GameManager y usa las actualizaciones externas (p.ej. selección de personajes)")]
    [SerializeField] private bool useExternalMode = false;

    private float lastRemaining = 0f;
    private float lastTotal = 0f;

    // ===== Ventana de respuesta de la cadena =====
    // Mientras está abierta, el reloj muestra su cuenta atrás (segundos:centésimas) en rojo parpadeante y da un saltito cada segundo.
    private bool _chainMode;
    private int _chainLastSecond = -1;
    private Vector2 _textBasePos;
    private bool _textBaseSaved;
    private static readonly Color ChainRed = new Color(1f, 0.18f, 0.18f);
    private static readonly Color ChainRedDim = new Color(0.55f, 0.05f, 0.05f);

    private void LateUpdate()
    {
        if (timerText == null || useExternalMode) { if (_chainMode) ExitChainMode(); return; }
        var gm = GameManager.Instance;
        var chain = gm != null ? gm.Chain : null;
        bool open = chain != null && chain.IsWindowOpen && chain.WindowRemaining > 0f && chain.WindowRemaining < 3600f; // sin límite: no hay cuenta atrás que mostrar
        if (!open) { if (_chainMode) ExitChainMode(); return; }
        if (!_chainMode) EnterChainMode();
        float rem = chain.WindowRemaining;
        int secs = Mathf.FloorToInt(rem);
        int cents = Mathf.Clamp(Mathf.FloorToInt((rem - secs) * 100f), 0, 99);
        timerText.text = $"{secs:00}:{cents:00}";
        // Parpadeo rojo
        float k = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 4f);
        timerText.color = Color.Lerp(ChainRedDim, ChainRed, k);
        // Saltito cada vez que pasa un segundo
        if (secs != _chainLastSecond)
        {
            if (_chainLastSecond >= 0) Jump();
            _chainLastSecond = secs;
        }
    }

    private void EnterChainMode()
    {
        _chainMode = true;
        _chainLastSecond = -1;
        var rt = timerText.rectTransform;
        if (!_textBaseSaved) { _textBasePos = rt.anchoredPosition; _textBaseSaved = true; }
        if (!timerText.gameObject.activeSelf) timerText.gameObject.SetActive(true);
    }

    private void ExitChainMode()
    {
        _chainMode = false;
        _chainLastSecond = -1;
        if (timerText == null) return;
        var rt = timerText.rectTransform;
        rt.DOKill();
        if (_textBaseSaved) rt.anchoredPosition = _textBasePos;
        rt.localScale = Vector3.one;
        if (useExternalMode) ExternalUpdate(lastRemaining, lastTotal);
        else HandleTimerUpdated(lastRemaining, lastTotal); // vuelve el reloj del turno
    }

    private void Jump()
    {
        var rt = timerText.rectTransform;
        rt.DOKill();
        if (_textBaseSaved) rt.anchoredPosition = _textBasePos;
        rt.localScale = Vector3.one;
        float h = Mathf.Max(6f, rt.rect.height * 0.18f);
        rt.DOPunchAnchorPos(new Vector2(0f, h), 0.28f, 1, 0f).SetUpdate(true);
        rt.DOPunchScale(Vector3.one * 0.12f, 0.28f, 1, 0f).SetUpdate(true);
    }

    private void OnEnable()
    {
        Subscribe();
    }

    private void Start()
    {
        Subscribe();
        RefreshInitialState();
    }

    private void OnDisable()
    {
        Unsubscribe();
    }

    private void Subscribe()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        gm.OnTurnTimerUpdated += HandleTimerUpdated;
        gm.OnPlayerTurnChanged += HandlePlayerTurnChanged;
    }

    private void Unsubscribe()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        gm.OnTurnTimerUpdated -= HandleTimerUpdated;
        gm.OnPlayerTurnChanged -= HandlePlayerTurnChanged;
    }

    private void RefreshInitialState()
    {
        if (timerText == null) return;
        // Si el GM ya arrancó, fuerza una actualización
        var gm = GameManager.Instance;
        if (gm != null)
        {
            // No tenemos un getter público del tiempo, así que el primer Update llegará pronto
            // Dejamos un placeholder por ahora
            timerText.text = "05:00"; // por defecto 5 minutos
            timerText.color = normalColor;
        }
    }

    private void HandlePlayerTurnChanged(int playerIndex)
    {
        if (useExternalMode) return; // en modo externo no reaccionamos a cambios de turno
        // Nuevo turno: resetear color
        if (timerText != null)
            timerText.color = normalColor;
    }

    private void HandleTimerUpdated(float remaining, float total)
    {
        if (useExternalMode) return; // en modo externo ignoramos eventos del GM
        lastRemaining = remaining;
        lastTotal = total;

        if (timerText == null || _chainMode)
            return; // durante la ventana de la cadena manda su cuenta atrás (se restaura al cerrarse)

        // Mostrar u ocultar según configuración
        if (hideWhenNoTimer)
        {
            bool active = total > 0f;
            if (timerText.gameObject.activeSelf != active)
                timerText.gameObject.SetActive(active);
            if (clockImage != null && clockImage.gameObject.activeSelf != active)
                clockImage.gameObject.SetActive(active);
        }

        // Formatear mm:ss
        int seconds = Mathf.CeilToInt(remaining);
        int mm = Mathf.Max(0, seconds / 60);
        int ss = Mathf.Max(0, seconds % 60);
        timerText.text = $"{mm:00}:{ss:00}";

        // Cambiar color si queda poco tiempo
        if (remaining <= warningThresholdSeconds)
            timerText.color = warningColor;
        else
            timerText.color = normalColor;
    }

    // ===== External Mode API =====
    public void SetExternalMode(bool enabled)
    {
        useExternalMode = enabled;
        if (enabled)
        {
            // Asegurar que el timer esté visible en modo externo
            if (timerText != null && !timerText.gameObject.activeSelf)
                timerText.gameObject.SetActive(true);
            if (clockImage != null && !clockImage.gameObject.activeSelf)
                clockImage.gameObject.SetActive(true);
        }
        else
        {
            // Al salir, resetear color
            if (timerText != null) timerText.color = normalColor;
        }
    }

    public void ExternalUpdate(float remaining, float total)
    {
        if (!useExternalMode || timerText == null) return;

        lastRemaining = remaining;
        lastTotal = total;

        // Mostrar/ocultar según configuración
        if (hideWhenNoTimer)
        {
            bool active = total > 0f;
            if (timerText.gameObject.activeSelf != active)
                timerText.gameObject.SetActive(active);
            if (clockImage != null && clockImage.gameObject.activeSelf != active)
                clockImage.gameObject.SetActive(active);
        }

        // Formatear mm:ss
        int seconds = Mathf.CeilToInt(Mathf.Max(0f, remaining));
        int mm = Mathf.Max(0, seconds / 60);
        int ss = Mathf.Max(0, seconds % 60);
        timerText.text = $"{mm:00}:{ss:00}";

        // Cambiar color si queda poco tiempo
        if (remaining <= warningThresholdSeconds)
            timerText.color = warningColor;
        else
            timerText.color = normalColor;
    }
}
