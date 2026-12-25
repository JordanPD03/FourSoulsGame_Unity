using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;
using TMPro;

/// <summary>
/// Gestiona la TIENDA de tesoros en el tablero: N cartas reveladas que los jugadores pueden comprar por 10 monedas.
/// Similar al sistema de monstruos: usa slots precolocados en la escena.
/// Todos los slots permanecen visibles; solo se rellenan tantos como haya en la tienda.
/// </summary>
public class TreasureShopManager : MonoBehaviour
{
    public static TreasureShopManager Instance { get; private set; }

    [Header("Shop Slots (Precolocados en escena)")]
    [Tooltip("Lista de TreasureSlot en la escena (máximo 4). Se muestran todos; se rellenan según la tienda.")]
    [SerializeField] private List<TreasureSlot> treasureSlots = new List<TreasureSlot>();
    
    [Header("Configuration")]
    [Tooltip("Slots de tienda iniciales (cantidad de cartas reveladas) - visualmente se muestran todos los slots")]
    #pragma warning disable CS0414 // guardado en escena/prefab, ya no se usa
    [SerializeField] private int initialSlotCount = 2;
    #pragma warning restore CS0414
    
    [Header("Prefab para instanciar cartas (Opcional)")]
    [Tooltip("Prefab de carta para mostrar los tesoros revelados (debe tener CardUI). Opcional si usas solo treasureImage.")]
    [SerializeField] private GameObject treasureCardPrefab;

    [Header("Deck Buy UI (Opcional)")]
    [Tooltip("Botón para comprar del mazo de tesoros (legacy, usa TreasureDeckUI si está disponible)")]
    [SerializeField] private Button buyFromDeckButton;
    [Tooltip("Componente visual del mazo de tesoros con hover/click")]
    [SerializeField] private TreasureDeckUI treasureDeckUI;
    [Tooltip("Texto de feedback (opcional)")]
    [SerializeField] private TMP_Text feedbackText;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject); return;
        }
        Instance = this;
    }

    private void Start()
    {
        // Indexar los slots
        for (int i = 0; i < treasureSlots.Count; i++)
        {
            if (treasureSlots[i] != null)
            {
                treasureSlots[i].SetIndex(i);
                // Suscribirse a clicks de cada slot
                treasureSlots[i].OnClicked += TryBuySlot;
                // Asegurar visibles en escena (no ocultamos slots por tamaño de tienda)
                treasureSlots[i].gameObject.SetActive(true);
                // Debug.Log($"[TreasureShopManager] Slot {i} indexado y suscrito a OnClicked");
            }
        }

        // No desactivamos slots: los mostramos todos y se rellenan según GameManager

        // Suscribir a eventos
        if (GameManager.Instance != null)
        {
            GameManager.Instance.OnShopUpdated += HandleShopUpdated;
        }

        if (buyFromDeckButton != null)
        {
            buyFromDeckButton.onClick.AddListener(OnBuyFromDeckClicked);
        }

        // Refrescar estado inicial
        RefreshFromGameState();
    }

    private void OnDestroy()
    {
        if (GameManager.Instance != null)
        {
            GameManager.Instance.OnShopUpdated -= HandleShopUpdated;
        }
        if (buyFromDeckButton != null)
        {
            buyFromDeckButton.onClick.RemoveListener(OnBuyFromDeckClicked);
        }
    }

    // Nota: ya no activamos/desactivamos slots; todos permanecen visibles

    // La fila de la tienda va del mazo de Tesoros (izquierda) hacia el centro: poco margen del lado del mazo y más hacia el centro,
    // para que quede pareja con la de monstruos (que se pega al centro y deja aire antes de su mazo)
    private readonly BoardRowLayout _layout = new BoardRowLayout { startMargin = 0.35f, endMargin = 0.7f };
    private int _baseSlotCount = -1;

    /// <summary>Hay más cartas en la tienda que espacios en la escena: se crean espacios (copias de uno original) y la fila se reacomoda
    /// en el mismo ancho, con cartas más chicas. Si vuelve a haber pocas (partida nueva), se quitan los espacios extra vacíos.</summary>
    private void EnsureSlotCount(int needed)
    {
        if (treasureSlots.Count == 0 || treasureSlots[0] == null) return;
        if (_baseSlotCount < 0)
        {
            _baseSlotCount = treasureSlots.Count;
            var ts0 = new List<Transform>();
            foreach (var s in treasureSlots) if (s != null) ts0.Add(s.transform);
            _layout.Capture(ts0);
        }
        bool changed = false;
        while (treasureSlots.Count < needed)
        {
            var template = treasureSlots.Find(s => s != null && !s.HasTreasure()) ?? treasureSlots[0];
            var last = treasureSlots[treasureSlots.Count - 1];
            var go = Instantiate(template.gameObject, template.transform.parent);
            go.name = $"{template.gameObject.name}_extra{treasureSlots.Count}";
            go.transform.SetPositionAndRotation(last.transform.position, last.transform.rotation);
            go.transform.localScale = last.transform.localScale;
            // Sin restos de la copia: carta, precio (se le pone uno propio) y visual de carta del prefab
            foreach (var pl in go.GetComponentsInChildren<ShopPriceLabel>(true)) DestroyImmediate(pl.gameObject);
            foreach (var cu in go.GetComponentsInChildren<CardUI>(true)) DestroyImmediate(cu.gameObject);
            var slot = go.GetComponent<TreasureSlot>();
            slot.ClearTreasure();
            slot.SetIndex(treasureSlots.Count);
            slot.OnClicked = null;
            slot.OnClicked += TryBuySlot;
            go.SetActive(true);
            treasureSlots.Add(slot);
            ShopPriceLabel.Attach(go);
            changed = true;
        }
        // Partida nueva con menos cartas: fuera los espacios extra vacíos (nunca los de la escena)
        while (treasureSlots.Count > Mathf.Max(_baseSlotCount, needed))
        {
            var lastSlot = treasureSlots[treasureSlots.Count - 1];
            if (lastSlot != null && lastSlot.HasTreasure()) break;
            treasureSlots.RemoveAt(treasureSlots.Count - 1);
            if (lastSlot != null) Destroy(lastSlot.gameObject);
            changed = true;
        }
        if (changed)
        {
            var ts = new List<Transform>();
            foreach (var s in treasureSlots) if (s != null) ts.Add(s.transform);
            _layout.Apply(ts, animate: true, onPlaced: t => { var sl = t.GetComponent<TreasureSlot>(); if (sl != null) sl.SetSizeFactor(_layout.LastFactor); });
        }
    }

    private void HandleShopUpdated(List<CardData> revealed)
    {
        EnsureSlotCount(revealed != null ? revealed.Count : 0);
        // Actualizar todos los slots: rellenar los primeros N con las cartas reveladas y vaciar el resto
        for (int i = 0; i < treasureSlots.Count; i++)
        {
            var slot = treasureSlots[i];
            if (slot == null) continue;

            CardData card = (revealed != null && i < revealed.Count) ? revealed[i] : null;

            if (card != null)
            {
                if (treasureCardPrefab != null)
                {
                    // Crear objeto visual de carta si se desea usar un prefab
                    var cardGO = Instantiate(treasureCardPrefab, slot.transform);
                    // Normalizar transform del prefab para evitar escalados inesperados al instanciar bajo un objeto en mundo
                    try
                    {
                        cardGO.transform.localScale = Vector3.one;
                        cardGO.transform.localRotation = Quaternion.identity;
                        cardGO.transform.localPosition = Vector3.zero;
                        // Si es UI (RectTransform), asegurar anchored position y escala
                        var rt = cardGO.GetComponent<RectTransform>();
                        if (rt != null)
                        {
                            rt.anchoredPosition3D = Vector3.zero;
                            rt.localScale = Vector3.one;
                        }
                    }
                    catch (System.Exception) { }

                    var cardUI = cardGO.GetComponent<CardUI>();
                    if (cardUI != null)
                    {
                        Sprite front = card.frontSprite;
                        if (front == null && !string.IsNullOrEmpty(card.frontSpritePath))
                        {
                            front = Resources.Load<Sprite>(card.frontSpritePath);
                        }
                        cardUI.SetCardData(card, front, null);
                    }
                    slot.SetTreasure(card, cardGO);
                    // Ensure visual sizing is recomputed now that we've assigned visuals
                    slot.RefitVisual();
                }
                else
                {
                    // Solo sprite del slot
                    slot.SetTreasure(card, null);
                    slot.RefitVisual();
                }
            }
            else
            {
                // Sin carta para este índice → mostrar placeholder vacío
                slot.ClearTreasure();
            }
        }
    }

    private void RefreshFromGameState()
    {
        if (GameManager.Instance == null) return;
        var revealed = GameManager.Instance.GetShopCards();
        HandleShopUpdated(revealed);
    }

    private void OnBuyFromDeckClicked()
    {
        if (GameManager.Instance == null) return;
        var player = GameManager.Instance.GetCurrentPlayer();
        if (player == null) return;
        if (GameManager.Instance.TryBuyFromTreasureDeck(player, out var bought, out var reason))
        {
            ShowFeedback($"Compraste del mazo: {bought.cardName}");
        }
        else
        {
            ShowFeedback(reason ?? "No se pudo comprar del mazo");
            GameManager.Instance.PlayDeniedFor();
        }
    }

    private void ShowFeedback(string msg)
    {
        if (feedbackText != null && !string.IsNullOrEmpty(msg))
        {
            feedbackText.text = msg;
        }
    }

    public void TryBuySlot(int index)
    {
        // Debug.Log($"[TreasureShopManager] TryBuySlot llamado para índice {index}");
        if (GameManager.Instance == null) return;
        if (index < 0 || index >= treasureSlots.Count) return;
        var slot = treasureSlots[index];
        if (slot == null || !slot.HasTreasure()) return;

        var card = slot.GetTreasure();
        // Debug.Log($"[TreasureShopManager] Abriendo preview para carta: {card.cardName}");
        // Preferir la preview grande en modo tienda (muestra Comprar/Cancelar)
        if (CardPreviewUI.Instance != null)
        {
            CardPreviewUI.Instance.ShowShopTreasure(card, index);
            return;
        }
        // Fallback: intentar usar CardPreviewManager (world-space side preview)
        if (CardPreviewManager.Instance != null)
        {
            CardPreviewManager.Instance.Show(card, slot.transform, new Vector3(-0.18f, 0.08f, 0f));
            return;
        }
        // Si no hay ningún sistema de preview disponible, avisar
        Debug.LogWarning($"[TreasureShopManager] No hay sistema de preview disponible para mostrar la carta de tienda: {card.cardName}");
    }

    /// <summary>
    /// Expande la tienda añadiendo más slots activos (hasta el máximo de 4)
    /// </summary>
    public bool ExpandShop(int newSlotCount)
    {
        // Visualmente no cambiamos activación; refrescamos desde el estado del GameManager
        RefreshFromGameState();
        return true;
    }

    /// <summary>Slot visual de la tienda por índice (el mismo índice que GameManager.GetShopCards).</summary>
    public TreasureSlot GetSlot(int index) => index >= 0 && index < treasureSlots.Count ? treasureSlots[index] : null;

    public int GetActiveSlotCount()
    {
        // El recuento activo ahora es igual al número de cartas reveladas en GameManager
        if (GameManager.Instance == null) return 0;
        return GameManager.Instance.GetShopCards()?.Count ?? 0;
    }
}
