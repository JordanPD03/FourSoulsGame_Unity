using UnityEngine;
using UnityEngine.EventSystems;
using DG.Tweening;

/// <summary>
/// Componente que, al pasar el mouse (o puntero) por encima, muestra una vista previa de la carta en la mesa.
/// Soporta CardData, CardDataSO o un Sprite directo (prioridad en ese orden).
/// </summary>
[DisallowMultipleComponent]
public class CardPreviewTarget : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    [Header("Datos de Carta (opcional)")]
    public CardData cardData;
    public CardDataSO cardDataSO;
    public Sprite spriteOverride;

    [Header("Comportamiento")]
    [Tooltip("Mostrar al pasar el cursor por encima")]
    public bool showOnHover = false;
    [Tooltip("Mostrar al hacer click")]
    public bool showOnClick = true;
    [Tooltip("Offset en unidades de mundo respecto a este objeto")]
    // Default offset: show preview to the LEFT of the card (more consistent with loot previews)
    public Vector3 worldOffset = new Vector3(-0.18f, 0.12f, 0f);
    [Tooltip("Si es true, forzar la preview grande (CardPreviewUI) en lugar de la pequeña world-space preview")]
    public bool preferLargePreview = true;

    [Header("Hover Animation")]
    public bool hoverScaleEnabled = true;
    public float hoverScaleFactor = 1.08f;
    public float hoverTween = 0.15f;

    private bool _isShown;
    private Vector3 _baseScale;

    private void Awake()
    {
        _baseScale = transform.localScale;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        // Respect global preview suppression (e.g., after pressing Use/Attack)
        if (CardPreviewUI.IsPreviewSuppressed()) return;
        if (hoverScaleEnabled)
        {
            transform.DOKill();
            transform.DOScale(_baseScale * hoverScaleFactor, hoverTween).SetEase(Ease.OutSine);
        }
        if (!showOnHover) return;
        // No mostrar preview mientras esté activo el targeting
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) return;
        Show();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (hoverScaleEnabled)
        {
            transform.DOKill();
            transform.DOScale(_baseScale, hoverTween).SetEase(Ease.OutSine);
        }
        if (!showOnHover) return;
        Hide();
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        // Respect global preview suppression
        if (CardPreviewUI.IsPreviewSuppressed()) return;
        if (!showOnClick) return;
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) return;
        Show();
    }

    public void Show()
    {
        // Respect global preview suppression
        if (CardPreviewUI.IsPreviewSuppressed()) return;
        // No mostrar preview mientras esté activo el targeting
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) return;
        if (CardPreviewManager.Instance == null) return;
        // If caller prefers the large preview UI, use CardPreviewUI directly when available
        // Usar SIEMPRE la preview grande cuando esté disponible
        if (CardPreviewUI.Instance != null)
        {
            if (cardData != null)
            {
                CardPreviewUI.Instance.ShowCardData(cardData);
                _isShown = true;
                return;
            }
            if (cardDataSO != null)
            {
                CardData tmp = cardDataSO.ToCardData();
                CardPreviewUI.Instance.ShowCardData(tmp);
                _isShown = true;
                return;
            }
            if (spriteOverride != null)
            {
                var tmp = new CardData(-1, "Preview", CardType.Loot, "") { frontSprite = spriteOverride, isFaceUp = true };
                CardPreviewUI.Instance.ShowCardData(tmp);
                _isShown = true;
                return;
            }
        }
        // Si no hay CardPreviewUI, opcionalmente podríamos caer al world-space preview, pero por requerimiento, lo desactivamos
    }

    public void Hide()
    {
        if (!_isShown) return;
        // Al ocultar, no necesitamos hacer nada con CardPreviewUI aquí; el cierre lo gestiona el propio UI
        _isShown = false;
    }

    private void OnDisable()
    {
        // Asegurar que se oculte si el objeto se desactiva
        _isShown = false;
        if (hoverScaleEnabled)
        {
            transform.DOKill();
            transform.localScale = _baseScale;
        }
    }
}
