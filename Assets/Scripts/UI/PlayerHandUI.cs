using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using DG.Tweening;

public class PlayerHandUI : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [Header("Configuración del abanico")]
    public float fanRadius = 300f; // (reservado si luego usamos arco real)
    [Tooltip("Ángulo máximo total del abanico (para pocas cartas)")]
    public float maxAngleRange = 60f;
    [Tooltip("Ángulo mínimo total del abanico (para muchas cartas)")]
    public float minAngleRange = 10f;
    [Tooltip("Espaciado máximo entre cartas (para pocas cartas)")]
    public float maxCardSpacing = 120f;
    [Tooltip("Espaciado mínimo entre cartas (para muchas cartas)")]
    public float minCardSpacing = 35f;

    [Header("Animación de Hover Base")]
    public float baseHoverLiftY = 30f; // cuánto se levantan todas las cartas al hacer hover en la mano
    public float hoverDuration = 0.3f;
    
    private List<RectTransform> cards = new List<RectTransform>();
    private Dictionary<RectTransform, Vector2> basePositions = new Dictionary<RectTransform, Vector2>(); // Posiciones originales sin hover
    private bool isHovering = false;
    private Canvas canvas;
    private Camera canvasCamera;
    private int boundPlayerId = -1; // Jugador cuya mano mostramos actualmente (simulación)

    // Orden de dibujo actual del canvas de la mano: los paneles grandes se ponen siempre por encima (AboveHandCanvas)
    private static Canvas s_handCanvas;
    public static int HandSortingOrder => s_handCanvas != null ? s_handCanvas.sortingOrder : 10000;

    // Exponer el estado de hover para otras clases (solo lectura)
    public bool IsHovering => isHovering;

    void Start()
    {
        // Obtener referencias al Canvas
        canvas = GetComponentInParent<Canvas>();
        if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
        {
            canvasCamera = canvas.worldCamera;
        }
        // Asegurar que la mano (Canvas) se renderice por encima de elementos del tablero (sprites world-space)
        if (canvas != null)
        {
            // Forzar override para controlar orden de render
            if (!canvas.overrideSorting) canvas.overrideSorting = true;
            // Intentar usar la capa 'UI' y un orden alto para que la mano quede por encima
            try
            {
                canvas.sortingLayerName = "UI";
            }
            catch { }
            s_handCanvas = canvas;
            int desiredOrder = 10000;
            if (canvas.sortingOrder < desiredOrder)
            {
                canvas.sortingOrder = desiredOrder;
                // Debug.Log($"[PlayerHandUI] Forzando canvas sortingOrder a {desiredOrder} para mostrar la mano encima del tablero");
            }
        }
        
        // Suscribirse a eventos del GameManager
        if (GameManager.Instance != null)
        {
            GameManager.Instance.OnCardDrawn += HandleCardDrawn;
            GameManager.Instance.OnCardPlayed += HandleCardPlayed;
            GameManager.Instance.OnCardDiscarded += HandleCardDiscarded;
        }
        
        // Registrar todas las cartas hijas (cada carta debe tener un RectTransform)
        foreach (Transform child in transform)
        {
            if (child.TryGetComponent(out RectTransform rect))
            {
                cards.Add(rect);
                
                // Asegurarse de que cada carta tenga el tracker
                if (rect.GetComponent<CardPositionTracker>() == null)
                {
                    rect.gameObject.AddComponent<CardPositionTracker>();
                }
            }
        }

        ArrangeCards();
    }

    void OnDestroy()
    {
        // Desuscribirse de eventos al destruir
        if (GameManager.Instance != null)
        {
            GameManager.Instance.OnCardDrawn -= HandleCardDrawn;
            GameManager.Instance.OnCardPlayed -= HandleCardPlayed;
            GameManager.Instance.OnCardDiscarded -= HandleCardDiscarded;
        }
    }

    public void BindToPlayer(PlayerData player)
    {
        boundPlayerId = (player != null) ? player.playerId : -1;
    }

    private bool IsBoundPlayer(PlayerData player)
    {
        return player != null && boundPlayerId >= 0 && player.playerId == boundPlayerId;
    }

    /// <summary>
    /// Elimina todos los elementos visuales de la mano y limpia estructuras internas.
    /// </summary>
    public void ResetHandVisual()
    {
        foreach (Transform child in transform)
        {
            Destroy(child.gameObject);
        }
        cards.Clear();
        basePositions.Clear();
        isHovering = false;
    }

    /// <summary>
    /// Maneja el evento cuando se roba una carta (ya está en la mano del jugador)
    /// </summary>
    private void HandleCardDrawn(PlayerData player, CardData cardData)
    {
        // Este evento se dispara DESPUÉS de que DrawCardController añade la carta visual
        // Solo necesitamos reorganizar si es necesario
        // Debug.Log($"[PlayerHandUI] {player.playerName} drew {cardData.cardName}");
    }

    private void HandleCardPlayed(PlayerData player, CardData cardData)
    {
        // Solo si corresponde al jugador actualmente bindeado a esta mano
        if (!IsBoundPlayer(player)) return;
        TryRemoveCardFromHandUI(cardData);
    }

    private void HandleCardDiscarded(PlayerData player, CardData cardData)
    {
        // En caso de descartes forzosos (o por si OnCardPlayed no llegó), solo si corresponde al jugador bindeado
        if (!IsBoundPlayer(player)) return;
        TryRemoveCardFromHandUI(cardData);
    }

    /// <summary>Cliente remoto: el servidor descartó esta carta de MI mano (Dice Room, penalización...): sale del abanico volando al descarte.
    /// Devuelve false si no estaba en el abanico (quien llama reconstruye la mano).</summary>
    public bool RemoveCardFlyingToDiscard(PlayerData player, CardData cardData)
    {
        if (!IsBoundPlayer(player) || cardData == null) return false;
        int before = cards.Count;
        TryRemoveCardFromHandUI(cardData, true);
        return cards.Count < before;
    }

    /// <summary>¿El abanico muestra más copias de 'cardId' que las que tiene la mano real del jugador? (= una ya salió de la mano)</summary>
    private bool VisualOutnumbersHand(int cardId)
    {
        var p = GameManager.Instance != null ? GameManager.Instance.GetPlayer(boundPlayerId) : null;
        if (p == null || p.hand == null) return true;
        int inHand = 0, shown = 0;
        foreach (var c in p.hand) if (c != null && c.cardId == cardId) inHand++;
        foreach (var rect in cards)
        {
            var ui = rect != null ? rect.GetComponent<CardUI>() : null;
            var cd = ui != null ? ui.GetCardData() : null;
            if (cd != null && cd.cardId == cardId) shown++;
        }
        return shown > inHand;
    }

    private void TryRemoveCardFromHandUI(CardData cardData, bool forceDiscardFlight = false)
    {
        if (cardData == null) return;

        RectTransform toRemove = null;
        CardUI uiComp = null;
        foreach (var rect in cards)
        {
            uiComp = rect != null ? rect.GetComponent<CardUI>() : null;
            if (uiComp != null && uiComp.GetCardData() == cardData)
            {
                toRemove = rect;
                break;
            }
        }

        // En un cliente remoto la carta del evento es otra instancia (ResolveCard): si es un descarte, buscar por cardId
        // Solo si la carta YA salió de la mano real: al JUGAR una carta, el servidor avisa primero "descartada" (con la carta aún en
        // la mano del cliente) y luego "jugada en el índice X". Con dos copias iguales, este fallback sacaba OTRA copia del abanico
        // y luego la jugada sacaba la correcta: desaparecían dos cartas y el abanico quedaba desfasado de la mano real.
        if (toRemove == null && GameManager.Instance != null && (GameManager.Instance.DiscardingFromHand || forceDiscardFlight) && (forceDiscardFlight || VisualOutnumbersHand(cardData.cardId)))
        {
            foreach (var rect in cards)
            {
                uiComp = rect != null ? rect.GetComponent<CardUI>() : null;
                var cd = uiComp != null ? uiComp.GetCardData() : null;
                if (cd != null && cd.cardId == cardData.cardId) { toRemove = rect; cardData = cd; break; }
            }
        }
        if (toRemove == null) return;

        bool flying = false;
        // Si es una carta de Loot usada, animar hacia la pila de descarte usando el sprite de la carta
        if (cardData.cardType == CardType.Loot && GameManager.Instance != null && (cardData.isSingleUse || GameManager.Instance.DiscardingFromHand || forceDiscardFlight)) // un Trinket jugado no va al descarte, pero uno descartado de la mano sí
        {
            try
            {
                // Calcular centro en pantalla de la carta
                if (canvas == null) canvas = GetComponentInParent<Canvas>();
                if (canvas != null && canvasCamera == null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                {
                    canvasCamera = canvas.worldCamera;
                }
                Vector2 screenPos = RectTransformUtility.WorldToScreenPoint(canvasCamera != null ? canvasCamera : Camera.main, toRemove.position);
                GameManager.Instance.AnimateCardToDiscard(cardData, screenPos);
                flying = true;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[PlayerHandUI] No se pudo iniciar animación a descarte: {ex.Message}");
            }
        }

        // Limpieza de estado visual/hover
        var hover = toRemove.GetComponent<CardHover>();
        if (hover != null) hover.ResetHover();
        toRemove.DOKill();

        // Sale del abanico YA (no al terminar una animación): al descartar varias a la vez, ArrangeCards de una cortaba la animación
        // de las otras y se quedaban un rato en la mano
        cards.Remove(toRemove);
        basePositions.Remove(toRemove);
        if (flying) Destroy(toRemove.gameObject); // ya hay una copia volando al descarte: el original desaparece en el acto
        else
        {
            var leaving = toRemove;
            // La carta que se va ya no reacciona al mouse: antes, un hover durante esta animación la cortaba (DOKill) y la
            // carta quedaba huérfana, agrandada encima de la mano para siempre
            if (hover != null) Destroy(hover);
            foreach (var g in leaving.GetComponentsInChildren<UnityEngine.UI.Graphic>(true)) g.raycastTarget = false;
            var lcg = leaving.GetComponent<CanvasGroup>();
            if (lcg == null) lcg = leaving.gameObject.AddComponent<CanvasGroup>();
            lcg.blocksRaycasts = false;
            lcg.interactable = false;
            leaving.DOScale(leaving.localScale * 0.8f, 0.15f).SetEase(Ease.InQuad).OnComplete(() => { if (leaving != null) Destroy(leaving.gameObject); });
            Destroy(leaving.gameObject, 0.6f); // respaldo: se destruye igual aunque algo corte la animación
        }
        ArrangeCards();
    }

    private float ComputeAngleRange(int count)
    {
        if (count <= 1) return 0f;
        // A más cartas, menor ángulo total
        float t = Mathf.InverseLerp(2f, 12f, Mathf.Clamp(count, 2, 12));
        return Mathf.Lerp(maxAngleRange, minAngleRange, t);
    }

    private float ComputeCardSpacing(int count)
    {
        if (count <= 1) return maxCardSpacing;
        // A más cartas, menor espaciado
        float t = Mathf.InverseLerp(2f, 12f, Mathf.Clamp(count, 2, 12));
        return Mathf.Lerp(maxCardSpacing, minCardSpacing, t);
    }

    /// <summary>
    /// Agrega una nueva carta (RectTransform) a la mano y actualiza el abanico.
    /// Asegura que tenga el CardPositionTracker.
    /// </summary>
    public void AddCardToHand(RectTransform newCard)
    {
        if (newCard == null) return;
        if (!cards.Contains(newCard))
        {
            cards.Add(newCard);
        }

        // Asegurar tracker de posiciones
        if (newCard.GetComponent<CardPositionTracker>() == null)
        {
            newCard.gameObject.AddComponent<CardPositionTracker>();
        }

        ArrangeCards();
    }

    public void ArrangeCards()
    {
        if (cards.Count == 0) return;

        float mid = (cards.Count - 1) / 2f;

        float dynamicAngleRange = ComputeAngleRange(cards.Count);
        float dynamicSpacing = ComputeCardSpacing(cards.Count);
        float angleStep = (cards.Count > 1) ? (dynamicAngleRange / (cards.Count - 1)) : 0f;

        for (int i = 0; i < cards.Count; i++)
        {
            RectTransform card = cards[i];

            // Calcula posición horizontal (desplazamiento centrado)
            float xOffset = (i - mid) * dynamicSpacing;

            // Calcula rotación en forma de abanico
            float angle = -(i - mid) * angleStep;

            // Calcular y guardar la posición base (sin hover)
            Vector2 basePos = new Vector2(xOffset, Mathf.Abs(i - mid) * -5f);
            basePositions[card] = basePos;

            // Actualizar el tracker de posiciones
            CardPositionTracker tracker = card.GetComponent<CardPositionTracker>();
            if (tracker != null)
            {
                tracker.basePosition = basePos;
                tracker.baseHoverPosition = new Vector2(basePos.x, basePos.y + baseHoverLiftY);
            }

            // Cancelar animaciones previas (una carta en hover pierde su agrandado: si no, quedaba grande tapando a sus vecinas)
            var ch = card.GetComponent<CardHover>();
            if (ch != null) ch.ForceUnhover();
            card.DOKill();

            // Aplicar posición y rotación
            card.anchoredPosition = basePos;
            card.localRotation = Quaternion.Euler(0, 0, angle);
        }

        // Asegurar orden de apilado: izquierda debajo, derecha encima
        for (int i = 0; i < cards.Count; i++)
        {
            cards[i].SetSiblingIndex(i);
        }
    }
    public void CardHovered(CardUI card)
    {
        // Por ejemplo, puedes levantar la carta o mostrar su detalle
        // Debug.Log($"Carta {card.name} fue resaltada.");
    }

    private bool _discardMarksShown;
    // Descarte en bloque: las cartas ya elegidas se ven apagadas hasta que se descartan todas
    private float _reconcileAt;
    private int _phantomChecks;

    /// <summary>
    /// Red de seguridad: si el abanico muestra una carta que ya NO está en la mano real (carta fantasma; p.ej. un Trinket jugado
    /// que quedó dibujado en la mano del cliente), se reconstruye la mano. Solo cuenta cartas de más, y solo si persiste ~1,5 s
    /// (una carta que está saliendo con su animación no lo dispara).
    /// </summary>
    private void ReconcilePhantoms(GameManager gm)
    {
        if (gm == null || Time.unscaledTime < _reconcileAt) return;
        _reconcileAt = Time.unscaledTime + 0.5f;
        var p = gm.GetPlayer(boundPlayerId);
        if (p == null || p.hand == null) { _phantomChecks = 0; return; }
        var inHand = new Dictionary<int, int>();
        foreach (var c in p.hand) if (c != null) { inHand.TryGetValue(c.cardId, out var n); inHand[c.cardId] = n + 1; }
        bool phantom = false;
        var shown = new Dictionary<int, int>();
        foreach (var rect in cards)
        {
            var ui = rect != null ? rect.GetComponent<CardUI>() : null;
            var cd = ui != null ? ui.GetCardData() : null;
            if (cd == null) continue;
            shown.TryGetValue(cd.cardId, out var s); shown[cd.cardId] = s + 1;
            inHand.TryGetValue(cd.cardId, out var h);
            if (s + 1 > h) phantom = true;
        }
        if (!phantom) { _phantomChecks = 0; return; }
        if (++_phantomChecks < 3) return;
        _phantomChecks = 0;
        Debug.LogWarning($"[PlayerHandUI] La mano mostrada tenía cartas que ya no están en la mano real de {p.playerName}: se reconstruye.");
        gm.RebuildHandUIForPlayer(p);
    }

    private void LateUpdate()
    {
        var gm = GameManager.Instance;
        ReconcilePhantoms(gm);
        LootDiscardFinishButton.Sync(); // botón "Listo" del descarte libre (Goat Head)
        bool marks = gm != null && gm.IsAwaitingLootDiscardSelection() && gm.HasLootDiscardPicks;
        if (!marks && !_discardMarksShown) return;
        _discardMarksShown = marks;
        foreach (var rect in cards)
        {
            if (rect == null) continue;
            var ui = rect.GetComponent<CardUI>();
            if (ui == null || ui.cardImage == null) continue;
            ui.cardImage.color = marks && gm.IsLootDiscardPicked(ui.GetCardData()) ? new Color(0.45f, 0.45f, 0.45f, 1f) : Color.white;
        }
    }

    public void CardClicked(CardUI card)
    {
        // Mostrar carta ampliada en el centro, o ejecutar su acción
        // Debug.Log($"Carta {card.name} fue seleccionada.");

        // Notificar al GameManager por si estamos en selección de descarte por muerte
        if (GameManager.Instance != null && card != null)
        {
            var data = card.GetCardData();
            if (data != null)
            {
                GameManager.Instance.NotifyHandCardClicked(data);
            }
        }
    }

    // Cuando el mouse entra en el área de la mano, levantar todas las cartas
    public void OnPointerEnter(PointerEventData eventData)
    {
        if (isHovering) return;
        isHovering = true;
        
        foreach (RectTransform card in cards)
        {
            // Cancelar animaciones previas
            card.DOKill();
            
            // Levantar cada carta desde su posición base
            if (basePositions.TryGetValue(card, out Vector2 basePos))
            {
                Vector2 hoverPos = new Vector2(basePos.x, basePos.y + baseHoverLiftY);
                card.DOAnchorPos(hoverPos, hoverDuration).SetEase(Ease.OutQuad);
                
                // Actualizar la posición de hover base en el tracker
                CardPositionTracker tracker = card.GetComponent<CardPositionTracker>();
                if (tracker != null)
                {
                    tracker.baseHoverPosition = hoverPos;
                }
                
                // Si la carta está seleccionada, aplicar el hover individual adicional
                CardUI cardUI = card.GetComponent<CardUI>();
                if (cardUI != null && cardUI.IsSelected)
                {
                    CardHover cardHover = card.GetComponent<CardHover>();
                    if (cardHover != null)
                    {
                        // Reactivar el hover individual inmediatamente (sin delay)
                        // Usamos Invoke con tiempo 0 para que se ejecute después de que termine el frame actual
                        cardHover.Invoke("ForceHover", hoverDuration);
                    }
                }
            }
        }
        
        // Asegurar orden de apilado antes de activar hover individual
        for (int i = 0; i < cards.Count; i++)
        {
            cards[i].SetSiblingIndex(i);
        }
        
        // Detectar si el cursor ya está sobre una carta y activar su hover individual
        Invoke(nameof(ActivateCardUnderCursor), 0.01f);
    }

    private void ActivateCardUnderCursor()
    {
        // Buscar la carta bajo el cursor
        foreach (RectTransform card in cards)
        {
            if (RectTransformUtility.RectangleContainsScreenPoint(card, Input.mousePosition, canvasCamera))
            {
                CardHover cardHover = card.GetComponent<CardHover>();
                if (cardHover != null)
                {
                    // Forzar hover en esta carta
                    cardHover.ForceHover();
                    break;
                }
            }
        }
    }

    // Cuando el mouse sale del área de la mano, bajar todas las cartas
    public void OnPointerExit(PointerEventData eventData)
    {
        if (!isHovering) return;
        isHovering = false;
        
        // Cancelar cualquier invocación pendiente
        CancelInvoke(nameof(ActivateCardUnderCursor));
        
        // NO ocultar el preview - se mantiene hasta presionar ESC o seleccionar otra carta
        // CardPreviewUI.Instance.HidePreview(); <- ELIMINADO
        
        foreach (RectTransform card in cards)
        {
            // Resetear hover individual si existe (excepto cartas seleccionadas)
            CardHover cardHover = card.GetComponent<CardHover>();
            if (cardHover != null)
            {
                // Cancelar cualquier invocación pendiente de ForceHover para evitar re-levantar tras salir
                cardHover.CancelInvoke("ForceHover");
                cardHover.ResetHover();
            }
            
            // Cancelar animaciones previas
            card.DOKill();
            
            // Volver a la posición base (sin hover)
            if (basePositions.TryGetValue(card, out Vector2 basePos))
            {
                card.DOAnchorPos(basePos, hoverDuration).SetEase(Ease.InQuad);
            }
        }

        // Restablecer orden de apilado base tras salir del hover de la mano
        for (int i = 0; i < cards.Count; i++)
        {
            cards[i].SetSiblingIndex(i);
        }
    }
}
