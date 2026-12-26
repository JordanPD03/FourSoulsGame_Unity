using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using DG.Tweening;

/// <summary>
/// Gestiona el mazo de tesoros en world-space (visualización de la carta superior).
/// Permite comprar por 10 monedas haciendo click.
/// Incluye animación de hover.
/// SOLO funciona con SpriteRenderer (world-space).
/// </summary>
public class TreasureDeckUI : MonoBehaviour
{
    [Header("Configuración")]
    [Tooltip("Sprite del dorso de tesoro (se muestra siempre)")]
    [SerializeField] private Sprite treasureBackSprite;
    
    [Header("Animación de Hover")]
    [Tooltip("Factor de escala al hacer hover")]
    [SerializeField] private float hoverScaleFactor = 1.08f;
    [Tooltip("Duración de la animación de hover")]
    [SerializeField] private float hoverTweenDuration = 0.15f;

    [Header("Compra")]
    [Tooltip("Costo de comprar del mazo")]
    #pragma warning disable CS0414 // guardado en escena/prefab, ya no se usa
    [SerializeField] private int buyCost = 10;
    #pragma warning restore CS0414

    [Header("Animación de Compra")]
    [Tooltip("Duración de la animación de vuelo del objeto hacia el jugador")]
    [SerializeField] private float purchaseAnimationDuration = 0.6f;
    [Tooltip("Prefab de carta para animar (si es null, clona el sprite del mazo)")]
    [SerializeField] private GameObject purchaseCardPrefab;

    private SpriteRenderer _spriteRenderer;
    private Vector3 _baseScale;
    private bool _isHovering;

    private void Awake()
    {
        // Solo modo world-space
        _spriteRenderer = GetComponent<SpriteRenderer>();

        if (_spriteRenderer != null)
        {
            if (treasureBackSprite != null)
            {
                _spriteRenderer.sprite = treasureBackSprite;
            }
            // Añadir collider si no existe para detectar clicks
            var collider = GetComponent<Collider2D>();
            if (collider == null)
            {
                var boxCollider = gameObject.AddComponent<BoxCollider2D>();
                // Ajustar tamaño del collider al sprite
                if (_spriteRenderer.sprite != null)
                {
                    boxCollider.size = _spriteRenderer.sprite.bounds.size;
                }
            }
        }
        else
        {
            Debug.LogWarning("[TreasureDeckUI] No se encontró SpriteRenderer en el objeto");
        }

        _baseScale = transform.localScale;
        if (_spriteRenderer != null) TreasurePeekEye.Attach(_spriteRenderer); // There's Options: ojo para mirar la cima
    }

    // Para world-space mode (SpriteRenderer)
    private void OnMouseEnter()
    {
        if (PanelMinimizeUtil.IsPointerOverBlockingPanel()) return;
        // En selección de objetivo el WorldTargetable anima el mazo (pulso): el hover no debe matar esa animación
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) return;
        OnHoverStart();
    }

    private void OnMouseExit()
    {
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) return;
        OnHoverEnd();
    }

    private void OnMouseDown()
    {
        if (PanelMinimizeUtil.IsPointerOverBlockingPanel()) return;
        // No comprar si este clic eligió el mazo como objetivo (o si hay una selección de objetivo en curso)
        if (TargetingManager.CompletedThisFrame || (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting)) return;
        // Verificar que no estemos sobre UI
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            return;
        if (TreasurePeekEye.HandleDeckClick(transform)) return; // There's Options: el ojo del centro solo muestra la carta
        TryBuyFromDeck();
    }

    private void OnHoverStart()
    {
        _isHovering = true;
        // Animación de hover
        transform.DOKill();
        transform.DOScale(_baseScale * hoverScaleFactor, hoverTweenDuration).SetEase(Ease.OutSine);
    }

    private void OnHoverEnd()
    {
        _isHovering = false;
        // Volver a escala normal
        transform.DOKill();
        transform.DOScale(_baseScale, hoverTweenDuration).SetEase(Ease.OutSine);
    }

    private void TryBuyFromDeck()
    {
        if (GameManager.Instance == null)
        {
            Debug.LogWarning("[TreasureDeckUI] GameManager no encontrado");
            return;
        }

        var player = GameManager.Instance.GetCurrentPlayer();
        if (player == null)
        {
            Debug.LogWarning("[TreasureDeckUI] No hay jugador actual");
            return;
        }

        if (!NetworkPrototypeHelper.IsMyTurn())
        {
            return;
        }

        // Verificar si el jugador tiene suficientes monedas
        int buyCostNow = GameManager.Instance.GetTreasurePrice(player, fromDeck: true);
        if (player.coins < buyCostNow)
        {
            // Debug.Log($"[TreasureDeckUI] {player.playerName} no tiene suficientes monedas ({player.coins}/{buyCost})");
            ShowFeedback($"Necesitas {buyCostNow} monedas");
            // Pequeña animación de "no válido"
            AnimateInvalidPurchase();
            GameManager.Instance.PlayDeniedFor();
            return;
        }

        // Verificar si puede realizar la acción
        if (!GameManager.Instance.CanPerformAction(player, "Buy"))
        {
            // Debug.Log($"[TreasureDeckUI] {player.playerName} no puede comprar en este momento");
            ShowFeedback("No puedes comprar ahora");
            AnimateInvalidPurchase();
            GameManager.Instance.PlayDeniedFor();
            return;
        }

        // Cliente remoto (prototipo de red): pedirle la compra al servidor y salir.
        // El resultado llega reflejado por eventos; no se reproduce la animación aquí.
        if (NetworkPrototypeHelper.IsRemoteClient)
        {
            NetworkGameBridge.Instance?.RequestBuyDeckServerRpc();
            return;
        }

        // Obtener el tablero del jugador ANTES de la compra para activar la supresión
        PlayerBoardDisplay targetBoard = null;
        if (UIRegistry.Instance != null)
        {
            UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out targetBoard);
        }

        // ACTIVAR supresión ANTES de la compra para evitar que OnCardPlayed llame a RefreshItems
        if (targetBoard != null)
        {
            targetBoard.SuppressItemRefresh(true);
        }

        // AHORA realizar la compra
        if (GameManager.Instance.TryBuyFromTreasureDeck(player, out var bought, out var reason))
        {
            // Debug.Log($"[TreasureDeckUI] {player.playerName} compró del mazo: {bought.cardName}");
            ShowFeedback($"Compraste: {bought.cardName}");
            // La animación (revelado en el centro + vuelo al tablero) la reproduce GameManager para todos
            SafeFx.Punch(transform, Vector3.one * 0.2f, 0.2f, 5, 0.5f); // blindado: siempre vuelve a su tamaño
        }
        else
        {
            Debug.LogWarning($"[TreasureDeckUI] No se pudo comprar: {reason}");
            ShowFeedback(reason ?? "No se pudo comprar");
            AnimateInvalidPurchase();
            GameManager.Instance.PlayDeniedFor();
            // Si falla la compra, restaurar el flag
            if (targetBoard != null)
            {
                targetBoard.SuppressItemRefresh(false);
            }
        }
    }

    private void AnimatePurchaseToPlayer(PlayerData player, CardData boughtCard, PlayerBoardDisplay targetBoard)
    {
        // El tablero ya fue obtenido y el flag ya está activo
        if (targetBoard == null || targetBoard.itemsContainer == null)
        {
            Debug.LogWarning("[TreasureDeckUI] targetBoard o itemsContainer es null");
            return;
        }

        // CALCULAR la posición del ÚLTIMO item (la compra ya se realizó, el item se agregó al final de la lista)
        Vector3 endWorldPos = targetBoard.GetLastItemWorldPosition();

        // Crear carta voladora en world-space
        GameObject flyingCard = CreateFlyingCardInWorld(boughtCard);
        if (flyingCard == null)
        {
            // Si falla, restaurar el refresh
            targetBoard.SuppressItemRefresh(false);
            targetBoard.ForceRefreshItems();
            return;
        }

        // Posiciones en world-space
        Vector3 startWorldPos = transform.position;
        
        flyingCard.transform.position = startWorldPos;
        flyingCard.transform.localScale = Vector3.one * 0.3f;

        // Punto medio del arco (en world-space)
        Vector3 midPoint = (startWorldPos + endWorldPos) * 0.5f;
        midPoint.y += 2f; // arco hacia arriba en unidades del mundo

        Vector3[] path = new Vector3[] { startWorldPos, midPoint, endWorldPos };

        // Animar en world-space
        var seq = DOTween.Sequence();
        seq.Append(flyingCard.transform.DOPath(path, purchaseAnimationDuration, PathType.CatmullRom, PathMode.Full3D).SetEase(Ease.InOutQuad));
        seq.Join(flyingCard.transform.DOScale(0.2f, purchaseAnimationDuration).SetEase(Ease.InQuad));

        seq.OnComplete(() =>
        {
            if (flyingCard != null) Destroy(flyingCard);
            // AHORA SÍ permitir y forzar el refresh para que aparezca el item
            if (targetBoard != null)
            {
                targetBoard.SuppressItemRefresh(false);
                targetBoard.ForceRefreshItems();
            }
        });

        // Pequeño pop en el mazo
        SafeFx.Punch(transform, Vector3.one * 0.2f, 0.2f, 5, 0.5f); // blindado: siempre vuelve a su tamaño
    }

    /// <summary>
    /// Convierte la posición de un Transform UI a world-space
    /// </summary>
    private Vector3 GetWorldPositionFromUI(Transform uiTransform)
    {
        if (uiTransform == null) return Vector3.zero;

        var rectTransform = uiTransform as RectTransform;
        if (rectTransform == null) return uiTransform.position;

        // Obtener el Canvas padre
        var canvas = rectTransform.GetComponentInParent<Canvas>();
        if (canvas == null) return uiTransform.position;

        // Convertir a screen point
        Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(canvas.worldCamera, rectTransform.position);

        // Convertir a world usando la cámara principal
        if (Camera.main != null)
        {
            // Usar z=0 para que quede en el plano del tablero
            Vector3 worldPos = Camera.main.ScreenToWorldPoint(new Vector3(screenPoint.x, screenPoint.y, 10f));
            worldPos.z = 0f;
            return worldPos;
        }

        return Vector3.zero;
    }

    /// <summary>
    /// Crea una carta voladora en world-space con SpriteRenderer
    /// </summary>
    private GameObject CreateFlyingCardInWorld(CardData card)
    {
        Sprite cardSprite = (card != null && card.frontSprite != null) ? card.frontSprite : treasureBackSprite;
        
        // Si la carta tiene frontSpritePath pero no frontSprite cargado, cargarlo
        if (cardSprite == null && card != null && !string.IsNullOrEmpty(card.frontSpritePath))
        {
            cardSprite = Resources.Load<Sprite>(card.frontSpritePath);
        }

        // Crear objeto en world-space
        GameObject cardGO = new GameObject("FlyingDeckCard");
        cardGO.transform.position = transform.position;
        
        // Añadir SpriteRenderer
        SpriteRenderer sr = cardGO.AddComponent<SpriteRenderer>();
        sr.sprite = cardSprite;
        
        // Configurar sorting layer para que se vea por encima del tablero
        if (_spriteRenderer != null)
        {
            sr.sortingLayerID = _spriteRenderer.sortingLayerID;
            sr.sortingOrder = _spriteRenderer.sortingOrder + 10; // Por encima de todo
        }
        else
        {
            sr.sortingLayerName = "Default";
            sr.sortingOrder = 100;
        }

        return cardGO;
    }

    private void AnimateSuccessfulPurchase()
    {
        // Pequeño "pop" al comprar (sin animación de vuelo)
        transform.DOKill();
        transform.localScale = _baseScale;
        SafeFx.Pulse(transform, 1.15f, 0.1f, 0.15f);
    }

    private void AnimateInvalidPurchase()
    {
        // Pequeño "shake" para indicar que no se puede
        transform.DOKill();
        transform.DOShakePosition(0.3f, strength: 0.1f, vibrato: 10, randomness: 90f, snapping: false, fadeOut: true);
    }

    private void ShowFeedback(string message)
    {
        // Si hay un sistema de feedback en TreasureShopManager, usarlo
        // Por ahora solo log
        // Debug.Log($"[TreasureDeckUI Feedback] {message}");
    }

    private void OnDisable()
    {
        // Limpiar tweens al desactivar
        transform.DOKill();
        if (_isHovering)
        {
            transform.localScale = _baseScale;
            _isHovering = false;
        }
    }
}
