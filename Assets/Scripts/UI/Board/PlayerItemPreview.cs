using UnityEngine;
using DG.Tweening;

/// <summary>
/// Componente que se agrega a las cartas de tesoro en el tablero del jugador
/// para mostrar preview al hacer hover
/// </summary>
public class PlayerItemPreview : MonoBehaviour
{
    [Header("Hover Settings")]
    [Tooltip("Factor de escala al hacer hover")]
    public float hoverScaleFactor = 1.15f;
    [Tooltip("Duración del tween de escala")]
    public float hoverTweenDuration = 0.2f;

    private CardData cardData;
    public CardData Card => cardData;
    public PlayerData Owner => ownerPlayer;
    private Sprite spriteData;
    private Vector3 originalScale;
    #pragma warning disable CS0414 // guardado en escena/prefab, ya no se usa
    private bool isHovering = false;
    #pragma warning restore CS0414
    private bool _scaleCaptured; // el escalado base se toma UNA vez: Initialize se repite en cada refresh y, con la carta en hover, tomaba la escala ya agrandada
    private PlayerData ownerPlayer;

    private void CaptureScale()
    {
        if (_scaleCaptured) return;
        _scaleCaptured = true;
        originalScale = transform.localScale;
    }

    /// <summary>Tamaño normal del objeto en el tablero (sin hover ni resaltado).</summary>
    public Vector3 RestScale { get { CaptureScale(); return originalScale; } }

    public void Initialize(CardData data)
    {
        cardData = data;
        CaptureScale();
    }

    /// <summary>
    /// Igual que Initialize(CardData), pero además guarda el dueño del objeto — necesario para
    /// que CardPreviewUI sepa si el jugador local puede activar este ítem (botón "Usar").
    /// </summary>
    public void Initialize(CardData data, PlayerData owner)
    {
        cardData = data;
        ownerPlayer = owner;
        CaptureScale();
    }

    public void Initialize(Sprite sprite)
    {
        spriteData = sprite;
        CaptureScale();
    }

    private void OnMouseEnter()
    {
        if (PanelMinimizeUtil.IsPointerOverBlockingPanel()) return;
        // Hover solo escala, no abre preview
        isHovering = true;
        // Objetivo resaltado (borde verde pulsante): el hover no debe matar su animación
        if (IsPulsingTarget()) return;

        // Escalar la carta
        transform.DOKill();
        transform.DOScale(originalScale * hoverScaleFactor, hoverTweenDuration).SetEase(Ease.OutBack);
    }

    private bool IsPulsingTarget()
    {
        var wt = GetComponent<WorldTargetable>();
        return wt != null && wt.IsHighlighted;
    }

    private void OnMouseExit()
    {
        isHovering = false;
        if (IsPulsingTarget()) return;

        // Restaurar escala
        transform.DOKill();
        transform.DOScale(originalScale, hoverTweenDuration).SetEase(Ease.OutSine);

        // No cerrar la preview aquí, se maneja desde CardPreviewUI
    }

    /// <summary>Si esta carta es el personaje de un jugador: su dueño (para el botón "Atacar" de Battle Royale).</summary>
    public PlayerData characterOwner;

    private void OnMouseDown()
    {
        if (WorldTargetable.AttackClickFrame == Time.frameCount) return; // el doble clic lanzó un ataque a este jugador: sin vista previa
        if (PanelMinimizeUtil.IsPointerOverBlockingPanel()) return;
        if (characterOwner != null && (TargetingManager.Instance == null || !TargetingManager.Instance.IsTargeting)
            && GuppysEyeIcon.HandleCharacterClick(characterOwner)) return; // Guppy's Eye: el ojo del centro muestra su mano
        // Si estamos en modo targeting (seleccionando objetivo para carta), NO abrir preview
        // El click debe procesarse por WorldTargetable/TargetingManager
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting)
        {
            // No hacer nada aquí, dejar que WorldTargetable maneje el click como objetivo
            return;
        }

        // Si estamos en modo de selección de descarte de item, usar CardPreviewUI para mostrar botón
        if (GameManager.Instance != null && GameManager.Instance.IsAwaitingItemDiscardSelection())
        {
            if (cardData != null && CardPreviewUI.Instance != null)
            {
                // Mostrar la carta del item como 'carta seleccionada' para que el botón use/descartar se configure igual que en mano
                // CardPreviewUI.ShowCardData no activa lógica de descarte para items (porque no hay CardUI asociado), así que usamos flujo manual
                CardPreviewUI.Instance.ShowCardData(cardData);
                // Forzar refresco del botón en modo item discard
                CardPreviewUI.Instance.ForceDiscardItemMode(cardData);
                return;
            }
        }

        // Caso normal: mostrar la carta con el botón "Usar" si es un objeto activable del
        // dueño (ownerPlayer) — se llama a CardPreviewUI directo (con el dueño) en vez de pasar
        // por CardPreviewManager.Show, que no conoce el dueño y siempre oculta el botón.
        if (cardData != null && CardPreviewUI.Instance != null)
        {
            CardPreviewUI.Instance.ShowCardData(cardData, false, ownerPlayer);
            return;
        }

        if (CardPreviewManager.Instance == null) return;
        if (cardData != null)
        {
            CardPreviewManager.Instance.Show(cardData, transform, new Vector3(0f, 0.15f, 0f));
        }
        else if (spriteData != null)
        {
            CardPreviewManager.Instance.Show(spriteData, transform, new Vector3(0f, 0.15f, 0f));
            if (characterOwner != null && CardPreviewUI.Instance != null) CardPreviewUI.Instance.ShowPlayerAttackOption(characterOwner); // Battle Royale: botón "Atacar"
        }
    }

    private void OnDestroy()
    {
        // Limpiar tweens
        transform.DOKill();

        // No es necesario ocultar la preview aquí
    }
}
