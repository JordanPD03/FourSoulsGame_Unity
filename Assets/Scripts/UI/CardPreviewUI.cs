using UnityEngine;
using UnityEngine.UI;
using TMPro;
using DG.Tweening;
using UnityEngine.EventSystems;
using System.Linq;

/// <summary>
/// Muestra una vista ampliada de la carta seleccionada en el lado izquierdo de la pantalla
/// </summary>
public partial class CardPreviewUI : MonoBehaviour
{
    public static CardPreviewUI Instance { get; private set; }

    [Header("Referencias")]
    public Image previewImage;              // Imagen que muestra la carta ampliada
    public RectTransform previewContainer;  // Contenedor de la preview
    public Button useButton;                // Botón para usar/jugar la carta seleccionada
    public Button attackButton;             // Botón para atacar monstruo
    public Button cancelButton;             // Botón para cerrar/cancelar
    [Header("Button UI (Optional)")]
    [Tooltip("Texto del botón de usar/descartar (opcional)")]
    public TextMeshProUGUI useButtonLabel;
    [Tooltip("Fondo del botón de usar/descartar (opcional)")]
    public Image useButtonBackground;
    [Header("Materials")]
    [Tooltip("Material para mostrar la preview en escala de grises (opcional)")]
    public Material grayscaleMaterial;

    [Header("Animación de Compra")]
    [Tooltip("Duración de la animación de vuelo de la carta comprada")]
    public float purchaseAnimationDuration = 0.6f;
    [Tooltip("Prefab opcional para la carta voladora (si es null, usa un Image)")]
    public GameObject purchaseCardPrefab;

    private Material _defaultPreviewMaterial;

    [Header("Configuración")]
    public Vector2 previewPosition = new Vector2(-600f, 0f); // Posición en pantalla (izquierda)
    public Vector2 previewSize = new Vector2(400f, 600f);    // Tamaño de la preview
    public float animationDuration = 0.3f;
    public Ease animationEase = Ease.OutBack;

    private CardUI currentSelectedCard;
    private MonsterSlot currentSelectedMonster;
    private bool isShowing = false;
    public bool IsShowing => isShowing;
    public bool IsPreviewShowing => isShowing;
    /// <summary>Última carta abierta con ShowCardData (para saber si un aviso sigue mostrando la misma carta).</summary>
    public CardData LastShownData { get; private set; }

    /// <summary>
    /// Animaciones grandes en pantalla (presentación de almas globales, alma ganada, revelado de tesoro) o pantalla de victoria:
    /// las cartas de la mesa no muestran preview ni se pueden pulsar.
    /// </summary>
    /// <summary>
    /// Este jugador tiene abierto un panel en el que tiene que decidir algo (elección, ordenar mazo, descartes, Restock...):
    /// los avisos automáticos (carta usada, habitación que entra) no se abren encima para no taparle los botones.
    /// </summary>
    public static bool LocalPanelOpen =>
        CardDecisionPromptUI.IsOpen || ShopMultiPicker.IsActive
        || (DiscardBrowserUI.Instance != null && DiscardBrowserUI.Instance.IsOpen)
        || (RoomChangePromptUI.Instance != null && RoomChangePromptUI.Instance.IsOpen)
        || (DeckRearrangeUI.Instance != null && DeckRearrangeUI.Instance.IsOpen);

    public static bool BoardInputLocked
    {
        get
        {
            var gm = GameManager.Instance;
            return GameManager.TreasureRevealActive || BoardCover.Active || (gm != null && (gm.SetupIntroRunning || gm.IsGameOver));
        }
    }

    /// <summary>Sube la vista previa (y sus botones/paneles) por encima de cualquier otro panel de su mismo canvas (p.ej. la cadena).</summary>
    /// <summary>
    /// Si hay una vista previa abierta y 'panel' (otro panel del mismo canvas) está dibujado por encima, sube la preview
    /// (el hijo del canvas que la contiene) para que quede SIEMPRE por encima del panel.
    /// </summary>
    public void EnsureAbove(Transform panel)
    {
        if (!isShowing || previewContainer == null || panel == null || panel.parent == null) return;
        Transform top = previewContainer;
        while (top != null && top.parent != panel.parent) top = top.parent;
        if (top == null || top == panel) return;
        if (top.GetSiblingIndex() < panel.GetSiblingIndex()) top.SetAsLastSibling();
    }

    public void BringToFront()
    {
        if (!isShowing) return;
        Transform[] parts = { previewContainer, _splitRoot, _abilityPanelRoot, _abilityOverlayRoot,
            useButton != null ? useButton.transform : null, cancelButton != null ? cancelButton.transform : null };
        foreach (var t in parts)
            if (t != null && t.gameObject.activeInHierarchy && t.parent != null) t.SetAsLastSibling();
    }
    private Color _useButtonDefaultColor;
    // Evita que el mismo click que abre la preview la cierre inmediatamente
    private float _ignoreClickUntil = 0f;
    // Global suppression window to prevent cards from re-opening previews immediately
    private static float s_previewSuppressUntil = 0f;
    // Canvas raíz para cálculos de click fuera de la preview
    private Canvas _rootCanvas;

    public static bool IsPreviewSuppressed()
    {
        if (BoardInputLocked) return true;
        return Time.realtimeSinceStartup < s_previewSuppressUntil;
    }

    public static void SuppressPreviews(float seconds)
    {
        s_previewSuppressUntil = Time.realtimeSinceStartup + Mathf.Max(0f, seconds);
    }

    // Modo de confirmación de descarte (por muerte u otros efectos)
    private bool discardSelectionMode = false;

    void Awake()
    {
        // Singleton
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Destroy(gameObject);
            return;
        }

        // Configurar el contenedor
        if (previewContainer != null)
        {
            previewContainer.anchoredPosition = previewPosition;
            previewContainer.sizeDelta = previewSize;
            previewContainer.localScale = Vector3.zero; // Empezar oculto
        }

        // Cachear Canvas raíz para tests de pointer dentro/fuera
        if (previewContainer != null)
        {
            _rootCanvas = previewContainer.GetComponentInParent<Canvas>(includeInactive: true);
        }

        if (useButton != null)
        {
            useButton.onClick.RemoveAllListeners();
            useButton.onClick.AddListener(OnUseClicked);
            // Pruned verbose log
            // Autodetectar label si no está asignado
            if (useButtonLabel == null)
            {
                useButtonLabel = useButton.GetComponentInChildren<TextMeshProUGUI>(true);
            }
            // La fuente nueva es más ancha: textos como "Comprar (10)" hacían salto de línea.
            // Sin ajuste de línea y con autoajuste de tamaño para que siempre entren en el botón.
            if (useButtonLabel != null)
            {
                useButtonLabel.textWrappingMode = TextWrappingModes.NoWrap;
                useButtonLabel.enableAutoSizing = true;
                useButtonLabel.fontSizeMax = Mathf.Max(useButtonLabel.fontSize, 12f);
                useButtonLabel.fontSizeMin = 8f;
            }
        }
        if (attackButton != null)
        {
            attackButton.onClick.RemoveAllListeners();
            attackButton.onClick.AddListener(OnAttackClicked);
        }
        if (cancelButton != null)
        {
            cancelButton.onClick.RemoveAllListeners();
            cancelButton.onClick.AddListener(HidePreview);
        }

        if (previewImage != null)
        {
            _defaultPreviewMaterial = previewImage.material;
        }

        // Ocultar botones inicialmente para evitar estados inconsistentes en escena
        if (useButton != null) useButton.gameObject.SetActive(false);
        if (attackButton != null) attackButton.gameObject.SetActive(false);
        if (cancelButton != null) cancelButton.gameObject.SetActive(false);
    }

    // Modeling Clay: su icono (sin fondo) sobre la preview de sus copias, a la derecha del dibujo
    private RectTransform _clayIcon;
    private void UpdateClayIcon()
    {
        if (previewImage == null) return;
        var d = LastShownData;
        bool glitch = d != null && d.IsGlitchCopy; // Glitch: mismo icono de origen, con el de Glitch
        bool show = isShowing && d != null && (d.IsClayCopy || glitch) && previewImage.sprite != null && previewImage.sprite == d.frontSprite;
        if (!show) { if (_clayIcon != null && _clayIcon.gameObject.activeSelf) _clayIcon.gameObject.SetActive(false); return; }
        if (_clayIcon == null)
        {
            var icon = GameManager.ClayIconSprite();
            if (icon == null) return;
            var go = new GameObject("ClayIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            _clayIcon = go.GetComponent<RectTransform>();
            _clayIcon.SetParent(previewImage.rectTransform, false);
            // Zona marcada por el usuario: a la derecha, abajo del dibujo de la carta
            _clayIcon.anchorMin = _clayIcon.anchorMax = new Vector2(0.85f, 0.44f);
            _clayIcon.pivot = new Vector2(0.5f, 0.5f);
            var img = go.GetComponent<Image>();
            img.sprite = icon;
            img.preserveAspect = true;
            img.raycastTarget = false;
        }
        var want = glitch ? GameManager.GlitchIconSprite() : GameManager.ClayIconSprite();
        var iconImg = _clayIcon.GetComponent<Image>();
        if (want != null && iconImg.sprite != want) iconImg.sprite = want;
        float w = previewImage.rectTransform.rect.width;
        float side = Mathf.Max(20f, w * 0.17f);
        _clayIcon.sizeDelta = new Vector2(side, side);
        _clayIcon.SetAsLastSibling();
        if (!_clayIcon.gameObject.activeSelf) _clayIcon.gameObject.SetActive(true);
    }

    void LateUpdate()
    {
        UpdateClayIcon();
    }

    void Update()
    {
        // Placebo / ? Card: si algo cerró la preview mientras se elige la habilidad, se vuelve a abrir (el efecto no se pierde)
        if (_copyPick != null && (!isShowing || previewContainer == null || !previewContainer.gameObject.activeInHierarchy)) { if (!OpenCopyPick(_copyPick)) { var cb = _copyPick; _copyPick = null; _copyPickItem = null; cb(0); } return; }
        if (_copyPick != null) return; // sin ESC ni clic afuera: hay que elegir
        RefreshLiveItemPreview();
        // Detectar tecla ESC para cerrar la preview
        if (ChatUI.EscPressed() && isShowing)
        {
            HidePreview();
        }

        // Ocultar al hacer click fuera del rectángulo de la preview (independiente de si el puntero está sobre alguna UI)
        if (isShowing && Input.GetMouseButtonDown(0))
        {
            // Ignorar clicks muy recientes que abrieron la preview (evita que el click que abrió la preview la cierre)
            if (Time.realtimeSinceStartup < _ignoreClickUntil) return;
            
            // IMPORTANTE: Si el click está sobre un BOTÓN de la preview, NO cerrar
            // Verificar si el raycast golpea uno de nuestros botones
            if (EventSystem.current != null)
            {
                var pointerData = new PointerEventData(EventSystem.current)
                {
                    position = Input.mousePosition
                };
                var results = new System.Collections.Generic.List<RaycastResult>();
                EventSystem.current.RaycastAll(pointerData, results);
                
                foreach (var result in results)
                {
                    if (result.gameObject != null)
                    {
                        // Si el click es sobre uno de nuestros botones, dejar que el botón lo maneje
                        if ((useButton != null && result.gameObject == useButton.gameObject) ||
                            (attackButton != null && result.gameObject == attackButton.gameObject) ||
                            (cancelButton != null && result.gameObject == cancelButton.gameObject) ||
                            (_abilityPanelRoot != null && result.gameObject.transform.IsChildOf(_abilityPanelRoot)) ||
                            (_abilityOverlayRoot != null && result.gameObject.transform.IsChildOf(_abilityOverlayRoot)) ||
                            (_splitRoot != null && result.gameObject.transform.IsChildOf(_splitRoot)))
                        {
                            // Pruned verbose log
                            return;
                        }
                    }
                }
            }
            
            bool insidePreview = false;
            if (previewContainer != null)
            {
                Camera cam = null;
                if (_rootCanvas != null)
                {
                    // For ScreenSpaceOverlay, camera must be null; for others, use canvas camera or main
                    if (_rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay)
                    {
                        cam = null;
                    }
                    else
                    {
                        cam = _rootCanvas.worldCamera != null ? _rootCanvas.worldCamera : Camera.main;
                    }
                }
                else
                {
                    cam = Camera.main;
                }
                insidePreview = RectTransformUtility.RectangleContainsScreenPoint(previewContainer, Input.mousePosition, cam);
                // Pruned verbose log
            }
            if (!insidePreview)
            {
                // Pruned verbose log
                HidePreview();
            }
        }

        // Si estamos mostrando una carta de mano y cambia el modo de selección, refrescar el botón Usar/Descartar
        if (isShowing && currentSelectedCard != null && useButton != null)
        {
            RefreshUseButtonForCurrentCard();
        }
    }

    private bool IsPointerOverWorldTargetable()
    {
        var cam = Camera.main;
        if (cam == null) return false;
        var mouse = Input.mousePosition;
        var world = cam.ScreenToWorldPoint(mouse);
        // 2D check
        var hits2D = Physics2D.OverlapPointAll((Vector2)world);
        if (hits2D != null)
        {
            for (int i = 0; i < hits2D.Length; i++)
            {
                if (hits2D[i] == null) continue;
                if (hits2D[i].GetComponentInParent<WorldTargetable>() != null) return true;
            }
        }
        // 3D check
        Ray ray = cam.ScreenPointToRay(mouse);
        if (Physics.Raycast(ray, out var hit3D, 1000f))
        {
            if (hit3D.collider != null && hit3D.collider.GetComponentInParent<WorldTargetable>() != null) return true;
        }
        return false;
    }

    private void RefreshUseButtonForCurrentCard()
    {
        var gm = GameManager.Instance;
        var data = currentSelectedCard != null ? currentSelectedCard.GetCardData() : null;
        if (gm == null || data == null) return;

        if (gm.IsAwaitingLootDiscardSelection())
        {
            bool valid = gm.IsValidLootDiscardCandidate(data);
            useButton.gameObject.SetActive(valid);
            useButton.interactable = valid;
            discardSelectionMode = valid;
            if (useButtonLabel != null) useButtonLabel.text = valid ? "Descartar" : "";
            if (useButtonBackground != null)
            {
                if (_useButtonDefaultColor == default(Color)) _useButtonDefaultColor = useButtonBackground.color;
                useButtonBackground.color = valid ? new Color(0.9f, 0.3f, 0.3f, 1f) : _useButtonDefaultColor;
            }
        }
        else if (gm.IsAwaitingItemDiscardSelection())
        {
            bool valid = gm.IsValidItemDiscardCandidate(data);
            useButton.gameObject.SetActive(valid);
            useButton.interactable = valid;
            discardSelectionMode = valid;
            if (useButtonLabel != null) useButtonLabel.text = valid ? "Descartar" : "";
            if (useButtonBackground != null)
            {
                if (_useButtonDefaultColor == default(Color)) _useButtonDefaultColor = useButtonBackground.color;
                useButtonBackground.color = valid ? new Color(0.9f, 0.3f, 0.3f, 1f) : _useButtonDefaultColor;
            }
        }
        else
        {
            var player = gm.GetCurrentPlayer();
            bool show = NetworkPrototypeHelper.CanPlayHandCard(data);
            if (!show && data != null && data.cardType == CardType.Loot && player != null) Debug.Log($"[Loot][DIAG] '{data.cardName}' no se puede jugar: {gm.ExplainLootPermission(NetworkPrototypeHelper.LocalActingPlayer() ?? player)}");
            useButton.gameObject.SetActive(show);
            useButton.interactable = show;
            discardSelectionMode = false;
            if (useButtonLabel != null) useButtonLabel.text = show ? "Usar" : "";
            if (useButtonBackground != null && _useButtonDefaultColor != default(Color)) useButtonBackground.color = _useButtonDefaultColor;
        }
    }

    private void ResetPreviewSize()
    {
        if (previewContainer != null) previewContainer.sizeDelta = previewSize;
    }

    /// <summary>Imagen horizontal (ancho > alto): usa un recuadro apaisado en vez del vertical, para no deformarla.</summary>
    private void ApplyPreviewSizeFor(Sprite sprite)
    {
        if (previewContainer == null) return;
        if (sprite != null && sprite.rect.width > sprite.rect.height * 1.05f)
        {
            float w = previewSize.y * 0.95f;
            previewContainer.sizeDelta = new Vector2(w, w * sprite.rect.height / sprite.rect.width);
        }
        else previewContainer.sizeDelta = previewSize;
    }

    /// <summary>
    /// Muestra la carta seleccionada en la preview
    /// </summary>
    public void ShowCard(CardUI card)
    {
        if (_copyPick != null) return; // eligiendo la habilidad copiada: no se cambia la preview
        ResetPreviewSize();
        if (card == null || previewImage == null) return;

        // Si ya hay una carta seleccionada, deseleccionarla primero
        if (currentSelectedCard != null && currentSelectedCard != card)
        {
            currentSelectedCard.Deselect();
        }

        // Asegurar que no estamos en modo monstruo
        currentSelectedMonster = null;

        currentSelectedCard = card;
        isShowing = true;
        HideAbilityPanel();

        // Restaurar material default (por si venimos de una preview en gris)
        if (previewImage != null && _defaultPreviewMaterial != null)
        {
            previewImage.material = _defaultPreviewMaterial;
        }

        // Actualizar la imagen
        previewImage.sprite = card.frontSprite;

        // Animar la aparición
        previewContainer.DOKill();
        previewContainer.DOScale(Vector3.one, animationDuration).SetEase(animationEase);
    // Ignorar clicks por un breve periodo para evitar que el mismo Input que abrió la preview la cierre
    _ignoreClickUntil = Time.realtimeSinceStartup + Mathf.Max(0.12f, animationDuration);

        // Botón contextual (Usar o Descartar durante selección de muerte)
        if (useButton != null)
        {
            bool show = false;
            bool interact = false;
            var gm = GameManager.Instance;
            var data = card.GetCardData();
            if (gm != null && data != null)
            {
                if (gm.IsAwaitingLootDiscardSelection())
                {
                    // En selección de descarte: mostrar solo si la carta es Loot válida del jugador objetivo
                    show = gm.IsValidLootDiscardCandidate(data);
                    interact = show;
                    discardSelectionMode = show;
                    if (useButtonLabel != null) useButtonLabel.text = "Descartar";
                    if (useButtonBackground != null)
                    {
                        if (_useButtonDefaultColor == default(Color)) _useButtonDefaultColor = useButtonBackground.color;
                        useButtonBackground.color = new Color(0.9f, 0.3f, 0.3f, 1f);
                    }
                }
                else if (gm.IsAwaitingItemDiscardSelection())
                {
                    // En selección de descarte de objeto: mostrar solo si es item válido controlado
                    show = gm.IsValidItemDiscardCandidate(data);
                    interact = show;
                    discardSelectionMode = show;
                    if (useButtonLabel != null) useButtonLabel.text = "Descartar";
                    if (useButtonBackground != null)
                    {
                        if (_useButtonDefaultColor == default(Color)) _useButtonDefaultColor = useButtonBackground.color;
                        useButtonBackground.color = new Color(0.9f, 0.3f, 0.3f, 1f);
                    }
                }
                else
                {
                    var player = gm.GetCurrentPlayer();
                    show = NetworkPrototypeHelper.CanPlayHandCard(data);
                    interact = show;
                    discardSelectionMode = false;
                    if (useButtonLabel != null) useButtonLabel.text = "Usar";
                    if (useButtonBackground != null && _useButtonDefaultColor != default(Color)) useButtonBackground.color = _useButtonDefaultColor;
                }
            }
            useButton.gameObject.SetActive(show);
            useButton.interactable = interact;
            // Pruned verbose log
        }
        // En modo carta, el botón de atacar no debe mostrarse
        if (attackButton != null)
        {
            attackButton.gameObject.SetActive(false);
        }
        if (cancelButton != null)
        {
            cancelButton.gameObject.SetActive(true);
        }
    }

    /// <summary>
    /// Oculta la preview y deselecciona todas las cartas
    /// </summary>
    private bool _roomPreviewRedirected; // la última carta mostrada era una habitación (se ve en la vista propia de RoomUI)

    public void HidePreview()
    {
        if (_copyPick != null) return; // eligiendo la habilidad copiada (Placebo / ? Card): la preview se queda abierta
        _attackTargetPlayer = null;
        _customUse = null;
        // Aviso de una habitación (Dice Room: "entra en juego"): su vista grande es de RoomUI y antes nunca se cerraba
        if (_roomPreviewRedirected) { _roomPreviewRedirected = false; if (RoomUI.Instance != null) RoomUI.Instance.HidePreview(); }
        if (!isShowing)
        {
            Debug.Log("[CardPreviewUI][DIAG] HidePreview() llamado pero isShowing ya era false, no-op.");
            return;
        }
        Debug.Log("[CardPreviewUI][DIAG] HidePreview() ejecutando (isShowing pasa a false).");

        isShowing = false;

        // Extender ligeramente la supresión al cerrar para evitar reabrir durante el cierre
        SuppressPreviews(Mathf.Max(0.2f, animationDuration));

        // Reset modo tienda
        shopMode = false;
        currentShopSlotIndex = -1;
        currentShopCard = null;

        // Deseleccionar la carta actual
        if (currentSelectedCard != null)
        {
            currentSelectedCard.Deselect();
            currentSelectedCard = null;
        }

        // Limpiar el monstruo actual
        currentSelectedMonster = null;

        // Animar la desaparición (restaurar material al terminar para que no recupere color durante el cierre)
        previewContainer.DOKill();
        previewContainer.DOScale(Vector3.zero, animationDuration).SetEase(Ease.InBack)
            .OnComplete(() =>
            {
                // Solo resetear si no se abrió otra preview durante la animación
                if (!isShowing && previewImage != null && _defaultPreviewMaterial != null)
                {
                    previewImage.material = _defaultPreviewMaterial;
                }
            });

        if (useButton != null)
        {
            useButton.gameObject.SetActive(false);
        }
        discardSelectionMode = false;
        if (useButtonBackground != null && _useButtonDefaultColor != default(Color)) useButtonBackground.color = _useButtonDefaultColor;
        if (attackButton != null)
        {
            attackButton.gameObject.SetActive(false);
        }
        if (cancelButton != null)
        {
            cancelButton.gameObject.SetActive(false);
        }
        HideAbilityPanel();
    }

    /// <summary>
    /// Muestra una carta arbitraria (por ejemplo, tope del descarte, o un objeto en el tablero).
    /// Puede forzar escala de grises. Si se pasa "owner" y la carta es un objeto Activo/De Paga
    /// del que owner es dueño (y puede activarse ahora), muestra el botón "Usar" para activarlo.
    /// </summary>
    // Carta que se veía al pedir la nueva preview: si es la misma, no se repite la animación de entrada
    private Sprite _prevShownSprite;
    private void MarkPreviewRequest() { _prevShownSprite = isShowing && previewImage != null && previewContainer != null && previewContainer.localScale.x > 0.5f ? previewImage.sprite : null; }
    private bool SamePreviewStillShown() => _prevShownSprite != null && previewImage != null && previewImage.sprite == _prevShownSprite;

    public void ShowCardData(CardData data, bool grayscale = false, PlayerData owner = null)
    {
        if (_copyPick != null) return; // eligiendo la habilidad copiada: no se cambia la preview
        MarkPreviewRequest();
        _attackTargetPlayer = null;
        _customUse = null;
        // Las habitaciones son horizontales: usan su propia vista previa (con su proporción real)
        if (data != null && data.cardType == CardType.Room && RoomUI.Instance != null)
        {
            // Había otra carta abierta (un monstruo): se cierra ella sola ANTES de mostrar la habitación. Antes quedaba abierta y su
            // "clic afuera" (el mismo clic que abrió la habitación) la cerraba llevándose también la habitación
            if (isShowing) { _roomPreviewRedirected = false; HidePreview(); }
            // Abierta por un clic del jugador (en la habitación, en un panel...): se queda hasta hacer clic afuera. Solo el aviso automático
            // de una habitación que entra en juego (no viene de un clic) se cierra solo a los 4 s
            bool byClick = Input.GetMouseButton(0) || Input.GetMouseButtonUp(0) || Input.GetMouseButton(1) || Input.GetMouseButtonUp(1);
            RoomUI.Instance.ShowPreview(data, LocalPanelOpen || byClick ? 0f : 4f); _roomPreviewRedirected = true; return;
        } // desde un panel (almas de un jugador: Gus): sin autocierre, que el panel abierto la cerraba al instante
        if (data == null || previewImage == null) return;
        LastShownData = data;

        // Si hay una carta de la mano seleccionada, deseleccionarla primero
        if (currentSelectedCard != null)
        {
            currentSelectedCard.Deselect();
            currentSelectedCard = null;
        }

        currentSelectedMonster = null;
        isShowing = true;
        // Ensure the UI is active and visible (some flows may have the preview disabled by default)
        if (!gameObject.activeInHierarchy) gameObject.SetActive(true);
        if (previewContainer != null)
        {
            var canvas = previewContainer.GetComponentInParent<Canvas>(includeInactive: true);
            if (canvas != null && !canvas.enabled) canvas.enabled = true;
            var cg = previewContainer.GetComponentInParent<CanvasGroup>(includeInactive: true);
            if (cg != null)
            {
                cg.alpha = 1f;
                cg.interactable = true;
                cg.blocksRaycasts = true;
            }
            previewContainer.gameObject.SetActive(true);
            previewContainer.SetAsLastSibling();
        }
        if (previewImage != null) previewImage.enabled = true;

        // Obtener sprite frontal
        Sprite front = data.frontSprite;
        if (front == null && !string.IsNullOrEmpty(data.frontSpritePath))
        {
            front = Resources.Load<Sprite>(data.frontSpritePath);
        }
        if (front != null)
        {
            previewImage.sprite = front;
        }

        // Las habitaciones son horizontales: el recuadro de la preview se adapta a la proporción de la imagen
        ApplyPreviewSizeFor(front);

        // Material en escala de grises opcional
        if (grayscale && grayscaleMaterial != null)
        {
            previewImage.material = grayscaleMaterial;
        }
        else if (_defaultPreviewMaterial != null)
        {
            previewImage.material = _defaultPreviewMaterial;
        }

    // Animación de entrada
        previewContainer.DOKill();
        if (!SamePreviewStillShown()) previewContainer.localScale = Vector3.zero; // la misma carta ya a la vista: sin volver a animar
        previewContainer.DOScale(Vector3.one, animationDuration).SetEase(animationEase);
    // Ignorar clicks por un breve periodo para evitar cierre inmediato al abrir
    _ignoreClickUntil = Time.realtimeSinceStartup + Mathf.Max(0.12f, animationDuration);
        // Safety: if the tween doesn't complete (e.g. DOTween not initialized or interrupted), ensure the container is visible
        DOVirtual.DelayedCall(animationDuration + 0.05f, () =>
        {
            try
            {
                // Solo si la preview SIGUE abierta: si HidePreview() corrió antes (p.ej. el turno
                // cambió justo después de abrirse un aviso), forzarla a visible la dejaba pegada en
                // pantalla para siempre, con isShowing=false y nada que volviera a ocultarla.
                if (isShowing && previewContainer != null && previewContainer.localScale.sqrMagnitude < 0.0001f)
                {
                    previewContainer.localScale = Vector3.one;
                    // Pruned verbose log
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning("[CardPreviewUI] Safety fallback exception: " + ex.Message);
            }
        });

        // Objetos con VARIAS habilidades en una carta (ej: The Bone) usan el panel de
        // selección de habilidad en vez del botón único "Usar".
        _activatableItemData = null;
        _activatableItemOwner = null;
        HideAbilityPanel();
        _liveItem = data;
        _liveOwner = owner;
        _liveSig = ComputeLiveSig();
        bool isMultiAbility = owner != null && data.cardType == CardType.Treasure
            && data.abilities != null && data.abilities.Count > 0;
        if (isMultiAbility)
        {
            ShowAbilityPanel(data, owner);
            discardSelectionMode = false;
            if (useButton != null && !_singleAbilityActive)
            {
                useButton.gameObject.SetActive(false);
                useButton.interactable = false;
                if (useButtonLabel != null) useButtonLabel.text = "";
                if (useButtonBackground != null && _useButtonDefaultColor != default(Color)) useButtonBackground.color = _useButtonDefaultColor;
            }
            if (attackButton != null) attackButton.gameObject.SetActive(false);
            if (cancelButton != null) cancelButton.gameObject.SetActive(true);
            return;
        }
        if (owner != null && data.cardType == CardType.Treasure && data.ShowsCounterBadge)
        {
            ShowCounterOnly(data); // objeto sin habilidades pero con contadores (The Dead Cat): se ve el contador igual que en The Bone
        }

        // Objeto activable (Activo/De Paga) del que "owner" es dueño y puede usarse ahora:
        // mostrar el botón "Usar". Antes ShowCardData SIEMPRE ocultaba este botón para
        // cualquier carta que no viniera de la mano — no había forma de activar un ítem.
        bool canActivateCheck = owner != null && GameManager.Instance != null && GameManager.Instance.CanActivateItem(owner, data);
        bool showActivateButton = owner != null
            && IsLocallyControlled(owner)
            && data.cardType == CardType.Treasure
            && data.itemActivationType != ItemActivationType.Passive
            && GameManager.Instance != null
            && canActivateCheck;
        Debug.Log($"[CardPreviewUI][DIAG] ShowCardData activación: carta='{data.cardName}', owner={(owner == null ? "NULL" : owner.playerName)}, cardType={data.cardType}, itemActivationType={data.itemActivationType}, isReady={data.isReady}, isPassive={data.isPassive}, CanActivateItem={canActivateCheck}, => showActivateButton={showActivateButton}");
        if (showActivateButton)
        {
            _activatableItemData = data;
            _activatableItemOwner = owner;
        }
        discardSelectionMode = false;

        if (useButton != null)
        {
            useButton.gameObject.SetActive(showActivateButton);
            useButton.interactable = showActivateButton;
            if (useButtonLabel != null) useButtonLabel.text = showActivateButton ? "Usar" : "";
            if (useButtonBackground != null && _useButtonDefaultColor != default(Color)) useButtonBackground.color = _useButtonDefaultColor;
        }
        if (attackButton != null) attackButton.gameObject.SetActive(false);
        if (cancelButton != null) cancelButton.gameObject.SetActive(true);
    }

    private CardData _activatableItemData;
    private PlayerData _activatableItemOwner;

    /// <summary>
    /// Verifica si una carta está seleccionada actualmente
    /// </summary>
    public bool IsCardSelected(CardUI card)
    {
        return currentSelectedCard == card;
    }

    /// <summary>
    /// Muestra un monstruo en la preview con botones de ataque
    /// </summary>
    public void ShowMonster(MonsterSlot monsterSlot)
    {
        if (_copyPick != null) return;
        MarkPreviewRequest();
        _attackTargetPlayer = null;
        _customUse = null;
        ResetPreviewSize();
        if (monsterSlot == null || monsterSlot.CurrentMonster == null || previewImage == null) return;

        // Gus (habitación que se ataca): vista previa de habitación (horizontal), con ATACAR debajo
        if (monsterSlot.IsRoomSlot && RoomUI.Instance != null)
        {
            var g = GameManager.Instance;
            bool showAtk = true, canAtk = false;
            if (g != null)
            {
                var cs = g.GetCombatSlot();
                if (cs != null && cs != monsterSlot) showAtk = false;
                else canAtk = cs != null || (g.GetCurrentPlayer() != null && g.CanPerformAction(g.GetCurrentPlayer(), "Attack"));
            }
            if (!NetworkPrototypeHelper.IsMyTurn()) canAtk = false;
            var roomSlot = monsterSlot;
            RoomUI.Instance.ShowPreview(roomSlot.CurrentMonster, 0f,
                showAtk ? (System.Action)(() => { _attackTargetPlayer = null; currentSelectedMonster = roomSlot; OnAttackClicked(); }) : null, canAtk);
            return;
        }

        // Si ya hay una carta seleccionada, deseleccionarla
        if (currentSelectedCard != null)
        {
            currentSelectedCard.Deselect();
            currentSelectedCard = null;
        }

        // Restaurar material default (por si venimos de una preview en gris)
        if (previewImage != null && _defaultPreviewMaterial != null)
        {
            previewImage.material = _defaultPreviewMaterial;
        }

        currentSelectedMonster = monsterSlot;
        isShowing = true;
        HideAbilityPanel();

        // Actualizar la imagen del monstruo
        if (monsterSlot.CurrentMonster.frontSprite != null)
        {
            previewImage.sprite = monsterSlot.CurrentMonster.frontSprite;
        }
        ApplyPreviewSizeFor(monsterSlot.CurrentMonster.frontSprite); // Gus (habitación): recuadro horizontal, sin deformar

        // Animar la aparición
    previewContainer.DOKill();
    if (!SamePreviewStillShown()) previewContainer.localScale = Vector3.zero; // la misma carta ya a la vista: sin volver a animar
    previewContainer.DOScale(Vector3.one, animationDuration).SetEase(animationEase);
    // Evitar que el mismo click que abre la preview la cierre inmediatamente
    _ignoreClickUntil = Time.realtimeSinceStartup + Mathf.Max(0.12f, animationDuration);

        // Mostrar botón de Atacar y Cancelar
        if (useButton != null)
        {
            useButton.gameObject.SetActive(false);
        }
        if (attackButton != null)
        {
            bool show = true;
            bool interact = false;
            var gm = GameManager.Instance;
            if (gm != null)
            {
                var player = gm.GetCurrentPlayer();
                // Si ya hay combate con OTRO monstruo, ocultar el botón
                var activeCombatSlot = gm.GetCombatSlot();
                if (activeCombatSlot != null && activeCombatSlot != monsterSlot)
                {
                    show = false;
                }
                else
                {
                    // Si no hay combate, permitir iniciar
                    if (activeCombatSlot == null)
                    {
                        interact = (player != null && gm.CanPerformAction(player, "Attack"));
                    }
                    else
                    {
                        // Misma criatura: permitir pedir siguiente tirada
                        interact = true; // si se está rodando, OnAttackClicked se encargará de ignorar
                    }
                }
            }
            // Prototipo de red: nunca interactuable si no es mi turno (aplica también al host).
            if (interact && !NetworkPrototypeHelper.IsMyTurn())
            {
                interact = false;
            }
            attackButton.gameObject.SetActive(show);
            attackButton.interactable = interact;
        }
        if (cancelButton != null)
        {
            cancelButton.gameObject.SetActive(true);
        }
    }

    /// <summary>
    /// Indica si la preview actualmente muestra a este monstruo/slot.
    /// </summary>
    public bool IsShowingMonster(MonsterSlot slot)
    {
        return isShowing && currentSelectedMonster == slot;
    }
}

// Handlers
public partial class CardPreviewUI
{
    // Modo Tienda
    private bool shopMode = false;
    private int currentShopSlotIndex = -1;
    private CardData currentShopCard = null;

    public void ShowShopTreasure(CardData data, int slotIndex)
    {
        if (_copyPick != null) return;
        MarkPreviewRequest();
        ResetPreviewSize();
        if (data == null || previewImage == null) return;

        // Reset selecciones previas
        if (currentSelectedCard != null)
        {
            currentSelectedCard.Deselect();
            currentSelectedCard = null;
        }
        currentSelectedMonster = null;

        // Configurar imagen
        Sprite front = data.frontSprite;
        if (front == null && !string.IsNullOrEmpty(data.frontSpritePath))
        {
            front = Resources.Load<Sprite>(data.frontSpritePath);
        }
        if (front != null)
        {
            previewImage.sprite = front;
        }

        // Estado
        isShowing = true;
        shopMode = true;
        HideAbilityPanel();
        currentShopSlotIndex = slotIndex;
        currentShopCard = data;

        // Asegurar activación y visibilidad del UI
        if (!gameObject.activeInHierarchy) gameObject.SetActive(true);
        if (previewContainer != null)
        {
            var canvas = previewContainer.GetComponentInParent<Canvas>(includeInactive: true);
            if (canvas != null)
            {
                // Force this preview's canvas to render on top so it won't be occluded by other canvases/world UI
                try
                {
                    canvas.overrideSorting = true;
                    canvas.sortingOrder = Mathf.Max(canvas.sortingOrder, 20000);
                    canvas.transform.SetAsLastSibling();
                    // Pruned verbose log
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning("[CardPreviewUI] Could not force parent Canvas sorting: " + ex.Message);
                }

                if (!canvas.enabled) canvas.enabled = true;
            }
            var cg = previewContainer.GetComponentInParent<CanvasGroup>(includeInactive: true);
            if (cg != null)
            {
                cg.alpha = 1f;
                cg.interactable = true;
                cg.blocksRaycasts = true;
            }
            previewContainer.gameObject.SetActive(true);
            previewContainer.SetAsLastSibling();
        }
        if (previewImage != null) previewImage.enabled = true;

        // Animación de entrada
        previewContainer.DOKill();
        if (!SamePreviewStillShown()) previewContainer.localScale = Vector3.zero; // la misma carta ya a la vista: sin volver a animar
        previewContainer.DOScale(Vector3.one, animationDuration).SetEase(animationEase);
    // Ignorar clicks por un breve periodo para evitar que el mismo Input que abrió la preview la cierre
    _ignoreClickUntil = Time.realtimeSinceStartup + Mathf.Max(0.12f, animationDuration);
    // Pruned verbose log

        // Configurar botones: Comprar / Cancelar
        if (useButton != null)
        {
            var gm = GameManager.Instance;
            var player = gm != null ? gm.GetCurrentPlayer() : null;
            bool canBuy = (gm != null && player != null && gm.CanPerformAction(player, "Buy") && player.coins >= gm.GetTreasurePrice(player));
            useButton.gameObject.SetActive(true);
            // Siempre clicable: si no puede comprar (ya compró / sin monedas), el clic suena a error (antes el botón deshabilitado no hacía nada)
            useButton.interactable = true;
            if (useButtonLabel != null)
            {
                if (gm != null && player != null)
                {
                    int shopPrice = gm.GetTreasurePrice(player);
                    // Con descuento (Blessing of Steam) el precio se muestra en verde claro
                    useButtonLabel.text = shopPrice < GameManager.BaseTreasurePrice ? $"<color=#8CFFA0>Comprar ({shopPrice})</color>" : $"Comprar ({shopPrice})";
                }
                else useButtonLabel.text = "Comprar (10)";
            }
            if (useButtonBackground != null && _useButtonDefaultColor != default(Color))
                useButtonBackground.color = canBuy ? _useButtonDefaultColor : Color.Lerp(_useButtonDefaultColor, Color.gray, 0.6f); // apagado si no puede
        }
        if (attackButton != null) attackButton.gameObject.SetActive(false);
        if (cancelButton != null) cancelButton.gameObject.SetActive(true);
    }

    private void OnUseClicked()
    {
        if (_customUse != null) { var cu = _customUse; _customUse = null; HidePreview(); cu(); return; } // The Capricious
        if (_copyPick != null) { HandleAbilityButtonClicked(_copyPickItem, null, 0); return; } // Placebo / ? Card: objeto de un solo efecto
        // Objeto de UNA sola habilidad (D6): el botón "Usar" activa esa habilidad
        if (_singleAbilityActive && _pendingAbilityItem != null)
        {
            HandleAbilityButtonClicked(_pendingAbilityItem, _pendingAbilityOwner, 0);
            return;
        }


        // Prototipo de red: bloquear cualquier acción si no es mi turno (aplica también
        // al host: GetCurrentPlayer() no distingue "jugador de turno" de "jugador que
        // controlo yo"). EXCEPCIÓN: confirmar mi propia selección de penalización de muerte
        // (ApplyDeathPenaltiesRoutine) — cualquier jugador puede morir y tener que elegir qué
        // descartar en CUALQUIER momento, no solo en su propio turno; bloquear acá por
        // IsMyTurn()==false le impedía a un jugador no-activo pagar su propia penalización.
        if (!NetworkPrototypeHelper.IsMyTurn() && !NetworkPrototypeHelper.IsMyDeathPenaltySelection() && !NetworkPrototypeHelper.CanPlayLootNow())
        {
            var currentP = GameManager.Instance != null ? GameManager.Instance.GetCurrentPlayer() : null;
            int localIdx = NetworkGameBridge.Instance != null ? NetworkGameBridge.Instance.LocalPlayerIndex : -999;
            Debug.LogWarning($"[CardPreviewUI][DIAG] OnUseClicked bloqueado por IsMyTurn()==false. currentPlayer={(currentP == null ? "null" : currentP.playerName + "#" + currentP.playerId)}, LocalPlayerIndex={localIdx}");
            GameManager.Instance?.PlayDeniedFor();
            HidePreview();
            return;
        }

        // MODO TIENDA (Comprar)
        if (shopMode)
        {
            // Pruned verbose log
            if (GameManager.Instance == null) { HidePreview(); return; }
            var gm = GameManager.Instance;
            var player = gm.GetCurrentPlayer();
            if (player == null) { HidePreview(); return; }
            if (!(gm.CanPerformAction(player, "Buy") && player.coins >= gm.GetTreasurePrice(player)))
            {
                gm.PlayDeniedFor(); // ya compró este turno o no le alcanzan las monedas
                useButton.transform.DOKill(true);
                useButton.transform.DOShakeScale(0.3f, 0.25f, 12, 90f, false);
                return;
            }

            int slotIndex = currentShopSlotIndex;
            CardData purchasedCard = currentShopCard; // capturar antes del refresh

            TreasureSlot sourceSlot = null;
            if (TreasureShopManager.Instance != null && slotIndex >= 0)
            {
                var slots = TreasureShopManager.Instance.GetComponentsInChildren<TreasureSlot>();
                if (slotIndex < slots.Length)
                {
                    sourceSlot = slots[slotIndex];
                }
            }

            // Cliente remoto (prototipo de red): pedirle la compra al servidor y salir.
            // El resultado (nuevo estado de la tienda, ítem ganado) llega reflejado por
            // eventos; no se reproduce la animación de vuelo de carta en este prototipo.
            if (NetworkPrototypeHelper.IsRemoteClient)
            {
                NetworkGameBridge.Instance?.RequestBuyShopServerRpc(slotIndex);
                HidePreview();
                return;
            }

            // Intentar compra (cierra preview solo si success dentro de método)
            AnimateShopPurchaseToPlayer(player, sourceSlot, slotIndex, purchasedCard);
            return;
        }

        // MODO CARTA DE MANO (Loot / Treasure) o item world-space en modo descarte
    // Pruned verbose log
        if (currentSelectedCard == null)
        {
            // Si estamos en selección de descarte de item y venimos de world-space, confirmar usando el dato forzado
            var gmCheck = GameManager.Instance;
            if (gmCheck != null && gmCheck.IsAwaitingItemDiscardSelection() && _forcedItemDiscardData != null)
            {
                HandleForcedItemDiscard();
                return;
            }
            // Activar un objeto Activo/De Paga (ver ShowCardData) — mismo criterio que el resto
            // de este método: cliente remoto le pide al servidor, local llama directo.
            if (_activatableItemData != null && _activatableItemOwner != null)
            {
                HandleActivateItemClicked();
                return;
            }
            Debug.LogWarning("[CardPreviewUI] currentSelectedCard es NULL");
            return;
        }
        if (GameManager.Instance == null)
        {
            Debug.LogWarning("[CardPreviewUI] GameManager.Instance es NULL");
            return;
        }

        var gm2 = GameManager.Instance;
        var player2 = NetworkPrototypeHelper.LocalActingPlayer() ?? gm2.GetCurrentPlayer();
        var data2 = currentSelectedCard.GetCardData();
        if (data2 == null) return;

        // SELECCIÓN DE DESCARTE (muerte)
        if (gm2.IsAwaitingLootDiscardSelection())
        {
            if (gm2.IsValidLootDiscardCandidate(data2))
            {
                // La confirmación real (remover la carta de la mano de verdad) solo puede
                // resolverla el servidor — acá se le pide, y se limpia la UI local sin mutar
                // nada mientras se espera la respuesta (que llega por los mirrors normales de
                // descarte/mano, ya existentes).
                if (NetworkPrototypeHelper.IsRemoteClient)
                {
                    NetworkGameBridge.Instance?.SubmitLootDiscardSelectionServerRpc(data2.cardId);
                    gm2.RemoteLootPickSubmitted(data2);
                }
                else
                {
                    gm2.ConfirmLootDiscardSelection(data2);
                }
                currentSelectedCard.Deselect();
                HidePreview();
            }
            return;
        }
        if (gm2.IsAwaitingItemDiscardSelection())
        {
            if (gm2.IsValidItemDiscardCandidate(data2))
            {
                if (NetworkPrototypeHelper.IsRemoteClient)
                {
                    NetworkGameBridge.Instance?.SubmitItemDiscardSelectionServerRpc(data2.cardId);
                    gm2.ClearLocalItemDiscardSelectionUIOnly();
                }
                else
                {
                    gm2.ConfirmItemDiscardSelection(data2);
                }
                currentSelectedCard.Deselect();
                HidePreview();
            }
            return;
        }

        if (player2 == null)
        {
            Debug.LogWarning("[CardPreviewUI] No hay jugador actual para usar carta");
            return;
        }

    // Pruned verbose log

        // Validaciones previas (fase / turno / mano)
        bool canPlayThis = data2.cardType == CardType.Loot ? gm2.CanPlayLootCard(player2, data2) : gm2.CanPerformAction(player2, "PlayCard");
        if (!canPlayThis)
        {
            if (useButton != null)
            {
                useButton.transform.DOKill();
                useButton.transform.DOShakeScale(0.3f, 0.25f, 12, 90f, false);
            }
            Debug.LogWarning($"[CardPreviewUI] No se puede jugar '{data2.cardName}' (acción no permitida)");
            return;
        }

        if (!player2.hand.Contains(data2))
        {
            if (useButton != null)
            {
                useButton.transform.DOKill();
                useButton.transform.DOShakeScale(0.3f, 0.25f, 12, 90f, false);
            }
            Debug.LogWarning($"[CardPreviewUI] La carta '{data2.cardName}' no está en la mano del jugador");
            return;
        }

        // Deseleccionar siempre antes de jugar para evitar estado visual inconsistente
        currentSelectedCard.Deselect();

        // Intentar jugar la carta
    // Pruned verbose log
        if (NetworkPrototypeHelper.IsRemoteClient)
        {
            int handIndex = player2.hand.IndexOf(data2);
            if (handIndex >= 0) NetworkGameBridge.Instance?.RequestPlayCardServerRpc(handIndex, data2.cardId);
            else NetworkGameBridge.Instance?.RequestMyCardsResync();
        }
        else
        {
            gm2.RequestPlayCard(player2, data2);
        }

        // Cerrar preview y suprimir re-open (RequestPlayCard manejará targeting si es necesario)
        HidePreview();
        SuppressPreviews(0.25f);
    }

    private PlayerData _attackTargetPlayer;

    /// <summary>
    /// Battle Royale: tras abrir la preview de la carta de personaje de 'target', muestra el botón "Atacar"
    /// (activo si es mi turno y puedo atacarlo, o pedir la siguiente tirada si ya lo estoy atacando).
    /// </summary>
    private System.Action _customUse; // The Capricious: el botón "Usar" de la carta de personaje

    public void ShowPlayerAttackOption(PlayerData target)
    {
        var gm = GameManager.Instance;
        // The Capricious: su habilidad también puede poner un objeto de la tienda en el descarte (botón en su carta de personaje)
        if (gm != null && target != null && target.character == CharacterType.TheCapricious && useButton != null
            && (!NetworkPrototypeHelper.IsNetworked || (NetworkGameBridge.Instance != null && NetworkGameBridge.Instance.LocalPlayerIndex == target.playerId)))
        {
            var owner = target;
            _customUse = () => gm.RequestCapriciousDiscard(owner);
            useButton.gameObject.SetActive(true);
            useButton.interactable = gm.CanUseCapriciousDiscard(owner);
            if (useButtonLabel != null) useButtonLabel.text = "Descartar de la tienda";
            if (attackButton != null) attackButton.gameObject.SetActive(false);
            return;
        }
        if (attackButton == null || gm == null || target == null || !gm.IsBattleRoyaleActive) return;
        var me = gm.GetCurrentPlayer();
        if (me == null || me == target || target.health <= 0) return;
        _attackTargetPlayer = target;
        bool interact = NetworkPrototypeHelper.IsMyTurn()
            && (gm.IsPvpInProgress ? gm.PvpTargetId == target.playerId : gm.CanAttackPlayer(me, target));
        attackButton.gameObject.SetActive(true);
        attackButton.interactable = interact;
        if (useButton != null) useButton.gameObject.SetActive(false);
    }

    private void OnAttackClicked()
    {
        if (_attackTargetPlayer != null)
        {
            var tp = _attackTargetPlayer;
            HidePreview();
            GameManager.Instance?.UiAttackPlayer(tp);
            return;
        }
        if (currentSelectedMonster == null || currentSelectedMonster.CurrentMonster == null) return;
        if (GameManager.Instance == null) return;
        if (!NetworkPrototypeHelper.IsMyTurn()) { HidePreview(); return; }

        var gm = GameManager.Instance;

        if (NetworkPrototypeHelper.IsRemoteClient)
        {
            var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
            int slotIndex = slots != null ? slots.IndexOf(currentSelectedMonster) : -1;
            if (slotIndex >= 0)
            {
                if (gm.IsInCombatSlot(currentSelectedMonster))
                {
                    NetworkGameBridge.Instance?.RequestCombatRollServerRpc();
                }
                else if (!gm.SlotCannotBeAttacked(currentSelectedMonster, hint: true)) // Stoney
                {
                    NetworkGameBridge.Instance?.RequestAttackServerRpc(slotIndex);
                }
            }
            HidePreview();
            return;
        }

        var player = gm.GetCurrentPlayer();
        if (player == null) return;

        // Si ya estamos en combate con este mismo slot, tratar el botón como "continuar" (pedir tirada)
        if (gm.IsInCombatSlot(currentSelectedMonster))
        {
            gm.RequestCombatRollNext(currentSelectedMonster);
            HidePreview();
            return;
        }

        // Delegar el combate al GameManager (maneja lock y múltiples tiradas)
        bool started = gm.BeginCombat(player, currentSelectedMonster);
        if (started)
        {
            // Atacar inmediatamente en el primer click desde la preview
            gm.RequestCombatRollNext(currentSelectedMonster);
        }

        // Ocultar la preview después de iniciar el combate
        HidePreview();
    }

    private void StartCombat(PlayerData attacker, MonsterSlot monsterSlot)
    {
        var monster = monsterSlot.CurrentMonster;
        
        // Lanzar el dado de combate (1d6)
        GameManager.Instance.RollDice(6, (rollResult) =>
        {
            // Debug.Log($"[Combat] {attacker.playerName} rolled {rollResult} vs Monster's {monster.diceRequirement}+ requirement");

            // Si el resultado del dado es >= al requisito, el jugador daña al monstruo
            if (rollResult >= monster.diceRequirement)
            {
                // Debug.Log($"[Combat] Hit! Monster takes {attacker.attackDamage} damage");
                
                // Animar el daño al monstruo
                monsterSlot.PlayTakeDamageAnimation();
                
                // Esperar a que termine la animación antes de aplicar el daño (evitar destruir el objeto durante tweens)
                DOVirtual.DelayedCall(0.4f, () =>
                {
                    MonsterSlotManager.Instance.DamageMonster(monsterSlot, attacker.attackDamage);
                });
            }
            else
            {
                // Si falla, el jugador recibe daño del monstruo
                // Debug.Log($"[Combat] Miss! Player takes {monster.attackDamage} damage");
                
                // Animar el ataque del monstruo
                monsterSlot.PlayAttackAnimation();
                
                // Aplicar daño al jugador después de la animación
                DOVirtual.DelayedCall(0.3f, () =>
                {
                    GameManager.Instance.ChangePlayerHealth(attacker, -monster.attackDamage);
                });
            }

            // Procesar trigger de combate (si existe) después de todas las animaciones
            DOVirtual.DelayedCall(0.7f, () =>
            {
                if (monsterSlot.CurrentMonster != null) // Verificar que no fue derrotado
                {
                    MonsterSlotManager.Instance.ProcessCombatRoll(monsterSlot, attacker, rollResult);
                }
            });
        });
    }

    /// <summary>
    /// Anima la compra de una carta de la tienda hacia el jugador
    /// </summary>
    private void AnimateShopPurchaseToPlayer(PlayerData player, TreasureSlot sourceSlot, int slotIndex, CardData purchasedCard)
    {
        // Obtener el tablero del jugador ANTES de hacer la compra
        PlayerBoardDisplay targetBoard = null;
        if (UIRegistry.Instance != null)
        {
            UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out targetBoard);
        }

        if (targetBoard == null || targetBoard.itemsContainer == null)
        {
            // Si no hay tablero, hacer la compra sin animación
            GameManager.Instance.TryBuyFromShopSlot(player, slotIndex, out var _);
            return;
        }

        // CALCULAR la posición de destino ANTES de la compra (cuando aún no está el nuevo item)
        Vector3 endWorldPos = targetBoard.GetNextItemWorldPosition();

        // SUPRIMIR el refresh automático durante la animación
        targetBoard.SuppressItemRefresh(true);

        // Intentar la compra (esto agrega el item al jugador, pero NO lo muestra por el flag)
        if (!GameManager.Instance.TryBuyFromShopSlot(player, slotIndex, out var reason))
        {
            // Si falla la compra, restaurar el flag y mantener la preview abierta (no se cerró antes)
            targetBoard.SuppressItemRefresh(false);
            Debug.LogWarning($"[CardPreviewUI] Falló la compra en slot {slotIndex}: {reason}");
            GameManager.Instance.PlayDeniedFor();
            // Feedback visual: pequeño shake del botón si sigue existiendo
            if (useButton != null && useButton.gameObject.activeInHierarchy)
            {
                useButton.transform.DOKill();
                useButton.transform.DOShakeScale(0.3f, 0.25f, 12, 90f, false);
            }
            return;
        }

        // Compra exitosa: ahora sí cerrar la preview (ya no necesitamos su estado interno)
        HidePreview();

        // Crear carta voladora en world-space con la carta comprada (NO la nueva del slot)
        GameObject flyingCard = CreateFlyingCardInWorld(sourceSlot, purchasedCard);
        if (flyingCard == null)
        {
            // Si no se pudo crear la carta voladora, hacer refresh inmediato
            targetBoard.SuppressItemRefresh(false);
            targetBoard.ForceRefreshItems();
            return;
        }

        // Posiciones en world-space
        Vector3 startWorldPos = sourceSlot.transform.position;
        
        flyingCard.transform.position = startWorldPos;
        flyingCard.transform.localScale = Vector3.one * 0.3f;

        // Pop en el slot de origen
        if (sourceSlot != null)
        {
            SafeFx.Punch(sourceSlot.transform, Vector3.one * 0.15f, 0.2f, 8, 0.8f); // blindado: el espacio siempre vuelve a su tamaño
        }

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
            // AHORA SÍ permitir el refresh y forzarlo para que aparezca el item real
            if (targetBoard != null)
            {
                targetBoard.SuppressItemRefresh(false);
                targetBoard.ForceRefreshItems();
            }
        });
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
    private GameObject CreateFlyingCardInWorld(TreasureSlot sourceSlot, CardData purchasedCard)
    {
        if (sourceSlot == null || purchasedCard == null)
        {
            Debug.LogWarning("[CardPreviewUI] CreateFlyingCardInWorld: slot o purchasedCard nulo");
            return null;
        }

        // Crear objeto en world-space
        GameObject cardGO = new GameObject("FlyingShopCard");
        cardGO.transform.position = sourceSlot.transform.position;
        
        // Añadir SpriteRenderer
        SpriteRenderer sr = cardGO.AddComponent<SpriteRenderer>();
        
        // USAR EL SPRITE CORRECTO de la carta comprada (NO del slot actual que ya fue actualizado)
        Sprite cardSprite = purchasedCard.frontSprite;
        if (cardSprite == null && !string.IsNullOrEmpty(purchasedCard.frontSpritePath))
        {
            cardSprite = Resources.Load<Sprite>(purchasedCard.frontSpritePath);
        }
        
        sr.sprite = cardSprite;
        
        // Configurar sorting layer para que se vea por encima del tablero
        if (sourceSlot.treasureRenderer != null)
        {
            sr.sortingLayerID = sourceSlot.treasureRenderer.sortingLayerID;
            sr.sortingOrder = sourceSlot.treasureRenderer.sortingOrder + 10; // Por encima de todo
        }
        else
        {
            sr.sortingLayerName = "Default";
            sr.sortingOrder = 100;
        }

    // Pruned verbose log

        return cardGO;
    }
}

// Extra helpers for item discard preview (items en tablero)
public partial class CardPreviewUI
{
    /// <summary>
    /// Fuerza mostrar el botón de descarte para un item world-space durante la selección de penalización de muerte.
    /// Se usa cuando se abre la preview desde PlayerItemPreview (que no tiene CardUI).
    /// </summary>
    public void ForceDiscardItemMode(CardData itemData)
    {
        if (useButton == null || itemData == null) return;
        var gm = GameManager.Instance;
        if (gm == null) return;
        if (!gm.IsAwaitingItemDiscardSelection()) return;
        bool valid = gm.IsValidItemDiscardCandidate(itemData);
        useButton.gameObject.SetActive(valid);
        useButton.interactable = valid;
        discardSelectionMode = valid;
        if (useButtonLabel != null) useButtonLabel.text = valid ? "Descartar" : "";
        if (useButtonBackground != null)
        {
            if (_useButtonDefaultColor == default(Color)) _useButtonDefaultColor = useButtonBackground.color;
            if (valid) useButtonBackground.color = new Color(0.9f, 0.3f, 0.3f, 1f);
            else useButtonBackground.color = _useButtonDefaultColor;
        }
    // Pruned verbose log
        // Guardar temporalmente como selectedCard null para que OnUseClicked identifique flujo item.
        currentSelectedCard = null; // Asegura que OnUseClicked NO trate como carta de mano.
        // Guardar referencia temporal en una variable auxiliar si quisiéramos ampliar lógica (no requerida ahora).
        _forcedItemDiscardData = valid ? itemData : null;
    }

    private CardData _forcedItemDiscardData; // Datos del item mostrado sin CardUI durante descarte

    // Extensión de OnUseClicked para manejar confirmación de descarte de item sin CardUI
    private void HandleForcedItemDiscard()
    {
        if (_forcedItemDiscardData == null) return;
        var gm = GameManager.Instance;
        if (gm == null) return;
        if (gm.IsAwaitingItemDiscardSelection() && gm.IsValidItemDiscardCandidate(_forcedItemDiscardData))
        {
            if (NetworkPrototypeHelper.IsRemoteClient)
            {
                NetworkGameBridge.Instance?.SubmitItemDiscardSelectionServerRpc(_forcedItemDiscardData.cardId);
                gm.ClearLocalItemDiscardSelectionUIOnly();
            }
            else
            {
                gm.ConfirmItemDiscardSelection(_forcedItemDiscardData);
            }
            _forcedItemDiscardData = null;
            HidePreview();
        }
    }

    /// <summary>
    /// Activa un objeto Activo/De Paga (botón "Usar" mostrado por ShowCardData). Si el efecto
    /// requiere objetivo, GameManager.RequestUseActiveItem abre el targeting local (igual que
    /// una bomba); en red, el servidor es quien decide eso, así que acá solo se pide la acción.
    /// </summary>
    private void HandleActivateItemClicked()
    {
        var gm = GameManager.Instance;
        if (gm == null || _activatableItemData == null || _activatableItemOwner == null) return;
        var item = _activatableItemData;
        var owner = _activatableItemOwner;
        _activatableItemData = null;
        _activatableItemOwner = null;

        if (!gm.CanActivateItem(owner, item))
        {
            gm.PlayDeniedFor();
            HidePreview();
            return;
        }

        if (NetworkPrototypeHelper.IsRemoteClient)
        {
            NetworkGameBridge.Instance?.RequestActivateItemServerRpc(item.cardId);
        }
        else
        {
            gm.RequestUseActiveItem(owner, item);
        }
        HidePreview();
    }

    #region Multi-Ability Picker (objetos con varias habilidades en una carta, ej: The Bone)

    // Construido en runtime la primera vez que hace falta (mismo patrón que
    // PlayerStatsUI.EnsureSoulPopup: GameObjects + Button/Image/TMP_Text por código, sin
    // prefab nuevo), reutilizado en cada apertura.
    private RectTransform _abilityPanelRoot;
    private TextMeshProUGUI _abilityPanelCountersLabel;
    private readonly System.Collections.Generic.List<Button> _abilityButtons = new System.Collections.Generic.List<Button>();
    private readonly System.Collections.Generic.List<TextMeshProUGUI> _abilityButtonLabels = new System.Collections.Generic.List<TextMeshProUGUI>();

    private void EnsureAbilityPanel()
    {
        if (_abilityPanelRoot != null || previewContainer == null) return;

        var rootGO = new GameObject("AbilityPanel", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        var rootRect = rootGO.GetComponent<RectTransform>();
        rootRect.SetParent(previewContainer, false);
        rootRect.anchorMin = new Vector2(0.5f, 0f);
        rootRect.anchorMax = new Vector2(0.5f, 0f);
        rootRect.pivot = new Vector2(0.5f, 1f);
        rootRect.anchoredPosition = new Vector2(0f, -10f);
        rootRect.sizeDelta = new Vector2(360f, 0f);

        var layout = rootGO.GetComponent<VerticalLayoutGroup>();
        layout.spacing = 8f;
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        layout.padding = new RectOffset(8, 8, 8, 8);
        var fitter = rootGO.GetComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var countersGO = new GameObject("CountersLabel", typeof(RectTransform), typeof(LayoutElement));
        countersGO.transform.SetParent(rootRect, false);
        _abilityPanelCountersLabel = countersGO.AddComponent<TextMeshProUGUI>();
        _abilityPanelCountersLabel.alignment = TextAlignmentOptions.Center;
        _abilityPanelCountersLabel.fontSize = 24;
        _abilityPanelCountersLabel.color = Color.white;
        countersGO.GetComponent<LayoutElement>().preferredHeight = 32f;

        _abilityPanelRoot = rootRect;
        _abilityPanelRoot.gameObject.SetActive(false);
    }

    private Button CreateAbilityButton()
    {
        var btnGO = new GameObject($"AbilityButton_{_abilityButtons.Count}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
        var btnRect = btnGO.GetComponent<RectTransform>();
        btnRect.SetParent(_abilityPanelRoot, false);
        btnGO.GetComponent<Image>().color = new Color(0.15f, 0.15f, 0.18f, 0.95f);
        btnGO.GetComponent<LayoutElement>().preferredHeight = 44f;

        var labelGO = new GameObject("Label", typeof(RectTransform));
        labelGO.transform.SetParent(btnRect, false);
        var labelRect = labelGO.GetComponent<RectTransform>();
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(10f, 4f);
        labelRect.offsetMax = new Vector2(-10f, -4f);
        var label = labelGO.AddComponent<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.fontSize = 18;
        label.color = Color.white;
        _abilityButtonLabels.Add(label);

        return btnGO.GetComponent<Button>();
    }

    private string AbilityCostText(ItemAbility ability)
    {
        switch (ability.costType)
        {
            case ItemActivationCostType.PayCounters: return $"gasta {ability.costAmount} contador(es)";
            case ItemActivationCostType.PayCoins: return $"paga {ability.costAmount}¢";
            case ItemActivationCostType.PayHealth: return $"paga {ability.costAmount} vida";
            case ItemActivationCostType.DiscardLoot: return $"descarta {ability.costAmount} loot";
            default: return "";
        }
    }

    // ---- Modo "click directo sobre la carta": cada habilidad es una zona transparente sobre su
    // fila impresa en la imagen (ItemAbility.cardRegionTop/Bottom), + contador verde en la
    // esquina inferior derecha de la imagen. ----
    private RectTransform _abilityOverlayRoot;
    private RectTransform _overlayCounterBadge;
    private TextMeshProUGUI _overlayCounterText;
    private readonly System.Collections.Generic.List<Button> _overlayButtons = new System.Collections.Generic.List<Button>();

    /// <summary>¿Este proceso controla a 'owner'? Si no, la preview del objeto es solo de visualización.</summary>
    private static bool IsLocallyControlled(PlayerData owner)
    {
        if (owner == null) return false;
        if (!NetworkPrototypeHelper.IsNetworked) return true;
        var bridge = NetworkGameBridge.Instance;
        return bridge != null && bridge.LocalPlayerIndex == owner.playerId;
    }

    // ---- Refresco en vivo: la preview de un objeto abierta refleja los cambios de turno/fase
    // (y de contadores/tapeo) sin tener que cerrarla y volver a abrirla. ----
    private CardData _liveItem;
    private PlayerData _liveOwner;
    private int _liveSig;

    /// <summary>Firma del estado que afecta lo que muestra la preview de un objeto.</summary>
    private int ComputeLiveSig()
    {
        var gm = GameManager.Instance;
        if (gm == null || _liveItem == null || _liveOwner == null) return 0;
        int sig = 17;
        sig = sig * 31 + _liveItem.counters;
        sig = sig * 31 + (_liveItem.isReady ? 1 : 0);
        sig = sig * 31 + (int)_liveItem.cardType;
        sig = sig * 31 + (_liveItem.abilities != null ? _liveItem.abilities.Count : 0);
        sig = sig * 31 + (IsLocallyControlled(_liveOwner) ? 1 : 0);
        if (_liveItem.abilities != null && _liveItem.abilities.Count > 0)
        {
            for (int i = 0; i < _liveItem.abilities.Count; i++)
                sig = sig * 31 + (gm.CanActivateAbility(_liveOwner, _liveItem, i) ? 1 : 0);
        }
        else
        {
            sig = sig * 31 + (gm.CanActivateItem(_liveOwner, _liveItem) ? 1 : 0);
        }
        return sig;
    }

    private void RefreshLiveItemPreview()
    {
        if (!isShowing || _liveItem == null || _liveOwner == null) return;
        if (currentSelectedCard != null || shopMode || discardSelectionMode || _forcedItemDiscardData != null) return;

        int sig = ComputeLiveSig();
        if (sig == _liveSig) return;
        _liveSig = sig;

        var item = _liveItem;
        var owner = _liveOwner;
        if (item.cardType == CardType.Treasure && item.abilities != null && item.abilities.Count > 0)
        {
            ShowAbilityPanel(item, owner); // recalcula interactable/contador de cada habilidad
            return;
        }

        // Objeto de una sola habilidad (o que dejó de tener habilidades, ej: ya se hizo alma):
        // ocultar los paneles multi-habilidad (sin perder el seguimiento en vivo) y mostrar/ocultar
        // "Usar" según pueda usarse ahora.
        if (_abilityPanelRoot != null) _abilityPanelRoot.gameObject.SetActive(false);
        if (_abilityOverlayRoot != null) _abilityOverlayRoot.gameObject.SetActive(false);
        if (_splitRoot != null) _splitRoot.gameObject.SetActive(false);
        if (item.cardType == CardType.Treasure && item.ShowsCounterBadge) ShowCounterOnly(item);
        _singleAbilityActive = false;
        _pendingAbilityItem = null;
        _pendingAbilityOwner = null;
        var gm = GameManager.Instance;
        bool show = gm != null && IsLocallyControlled(owner)
            && item.cardType == CardType.Treasure
            && item.itemActivationType != ItemActivationType.Passive
            && gm.CanActivateItem(owner, item);
        _activatableItemData = show ? item : null;
        _activatableItemOwner = show ? owner : null;
        if (useButton != null)
        {
            useButton.gameObject.SetActive(show);
            useButton.interactable = show;
            if (useButtonLabel != null) useButtonLabel.text = show ? "Usar" : "";
        }
    }

    // ---- Modo "botones partidos": todas las habilidades se muestran como botones donde va el botón
    // "Usar" (partiéndolo en N), cada uno con su color (ItemAbility.showAsButton/buttonColor). ----
    private RectTransform _splitRoot;
    private readonly System.Collections.Generic.List<Button> _splitButtons = new System.Collections.Generic.List<Button>();
    private readonly System.Collections.Generic.List<TextMeshProUGUI> _splitLabels = new System.Collections.Generic.List<TextMeshProUGUI>();

    // ---- Objeto de UNA sola habilidad (D6): se usa con el MISMO botón "Usar" de las cartas de Loot. ----
    private bool _singleAbilityActive;
    private CardData _pendingAbilityItem;
    private PlayerData _pendingAbilityOwner;

    private void ShowSingleAbilityUse(CardData item, PlayerData owner)
    {
        _singleAbilityActive = true;
        _pendingAbilityItem = item;
        _pendingAbilityOwner = owner;
        var gm = GameManager.Instance;
        bool show = useButton != null && IsLocallyControlled(owner);
        bool can = show && gm != null && gm.CanActivateAbility(owner, item, 0);
        if (useButton == null) return;
        useButton.gameObject.SetActive(show);
        useButton.interactable = can;
        if (useButtonLabel != null) useButtonLabel.text = show ? "Usar" : "";
        if (useButtonBackground != null && _useButtonDefaultColor != default(Color)) useButtonBackground.color = _useButtonDefaultColor;
    }

    private static bool HasButtonAbilities(CardData item)
    {
        if (item?.abilities == null || item.abilities.Count == 0) return false;
        foreach (var a in item.abilities) if (a == null || !a.showAsButton) return false;
        return true;
    }

    private void EnsureSplitRoot()
    {
        if (_splitRoot != null || useButton == null) return;
        var ub = (RectTransform)useButton.transform;
        var go = new GameObject("SplitUseButtons", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        _splitRoot = go.GetComponent<RectTransform>();
        _splitRoot.SetParent(ub.parent, false);
        _splitRoot.anchorMin = ub.anchorMin;
        _splitRoot.anchorMax = ub.anchorMax;
        _splitRoot.pivot = ub.pivot;
        _splitRoot.anchoredPosition = ub.anchoredPosition;
        _splitRoot.sizeDelta = ub.sizeDelta;
        _splitRoot.localScale = ub.localScale;
        var h = go.GetComponent<HorizontalLayoutGroup>();
        h.spacing = 4f;
        h.childAlignment = TextAnchor.MiddleCenter;
        h.childControlWidth = true;
        h.childControlHeight = true;
        h.childForceExpandWidth = true;
        h.childForceExpandHeight = true;
        _splitRoot.gameObject.SetActive(false);
    }

    private void ShowSplitButtons(CardData item, PlayerData owner)
    {
        EnsureSplitRoot();
        if (_splitRoot == null) return;
        // Mantener el mismo lugar que el botón "Usar" aunque la preview haya cambiado de tamaño
        var ub = (RectTransform)useButton.transform;
        _splitRoot.anchorMin = ub.anchorMin; _splitRoot.anchorMax = ub.anchorMax; _splitRoot.pivot = ub.pivot;
        _splitRoot.anchoredPosition = ub.anchoredPosition; _splitRoot.sizeDelta = ub.sizeDelta;

        while (_splitButtons.Count < item.abilities.Count)
        {
            // Clon del botón "Usar" estándar: misma forma, sprite, fuente y tamaño de texto que
            // "Usar"/"Cancelar"; solo cambian el texto y el color.
            var bgo = Object.Instantiate(useButton.gameObject, _splitRoot);
            bgo.name = $"SplitButton_{_splitButtons.Count}";
            bgo.SetActive(true);
            var btn = bgo.GetComponent<Button>();
            btn.onClick = new Button.ButtonClickedEvent();
            var cloneRt = (RectTransform)bgo.transform;
            cloneRt.localScale = Vector3.one;
            var txt = bgo.GetComponentInChildren<TextMeshProUGUI>(true);
            // Mismo tamaño de texto que "Cancelar" (sin autoajuste, que en un botón más grande agrandaba la letra)
            var cancelLbl = cancelButton != null ? cancelButton.GetComponentInChildren<TextMeshProUGUI>(true) : null;
            if (txt != null && cancelLbl != null)
            {
                txt.enableAutoSizing = false;
                txt.fontSize = cancelLbl.fontSize;
            }
            _splitButtons.Add(btn);
            _splitLabels.Add(txt);
        }

        var gm = GameManager.Instance;
        bool controlled = _copyPick != null || IsLocallyControlled(owner); // Placebo / ? Card: elige quien copia
        for (int i = 0; i < _splitButtons.Count; i++)
        {
            bool inUse = i < item.abilities.Count;
            _splitButtons[i].gameObject.SetActive(inUse && controlled && CopyPickAllows(i));
            if (!inUse) continue;

            var ability = item.abilities[i];
            bool canUse = gm != null && gm.CanActivateAbility(owner, item, i);
            bool single = item.abilities.Count == 1 && !ability.showAsButton;
            var c = single ? new Color(0.2f, 0.7f, 0.25f, 1f) : ability.buttonColor; c.a = 1f;
            // El color va en el Image (el sprite del botón es la forma); el tinte del Button solo atenúa/resalta
            var colors = _splitButtons[i].colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.92f, 0.92f, 0.92f, 1f);
            colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.45f, 0.45f, 0.45f, 0.8f);
            _splitButtons[i].transition = Selectable.Transition.ColorTint;
            _splitButtons[i].colors = colors;
            var splitImg = _splitButtons[i].targetGraphic as Image ?? _splitButtons[i].GetComponent<Image>();
            if (splitImg != null) splitImg.color = c;
            _splitButtons[i].interactable = _copyPick != null || canUse;
            _splitLabels[i].text = single ? "Usar" : ability.label;

            int capturedIndex = i;
            _splitButtons[i].onClick.RemoveAllListeners();
            _splitButtons[i].onClick.AddListener(() => HandleAbilityButtonClicked(item, owner, capturedIndex));
        }
        _splitRoot.gameObject.SetActive(true);
    }

    private static bool HasCardRegions(CardData item)
    {
        if (item?.abilities == null || item.abilities.Count == 0) return false;
        foreach (var a in item.abilities)
        {
            if (a == null || a.cardRegionBottom <= a.cardRegionTop) return false;
        }
        return true;
    }

    private void EnsureAbilityOverlay()
    {
        if (_abilityOverlayRoot != null || previewImage == null) return;

        var rootGO = new GameObject("AbilityOverlay", typeof(RectTransform));
        _abilityOverlayRoot = rootGO.GetComponent<RectTransform>();
        _abilityOverlayRoot.SetParent(previewImage.rectTransform, false);
        _abilityOverlayRoot.anchorMin = Vector2.zero;
        _abilityOverlayRoot.anchorMax = Vector2.one;
        _abilityOverlayRoot.offsetMin = Vector2.zero;
        _abilityOverlayRoot.offsetMax = Vector2.zero;

        // Contador verde (esquina inferior derecha de la imagen de la carta)
        var badgeGO = new GameObject("CounterBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        _overlayCounterBadge = badgeGO.GetComponent<RectTransform>();
        _overlayCounterBadge.SetParent(_abilityOverlayRoot, false);
        _overlayCounterBadge.anchorMin = _overlayCounterBadge.anchorMax = new Vector2(0.84f, 0.47f);
        _overlayCounterBadge.pivot = new Vector2(0.5f, 0.5f);
        _overlayCounterBadge.sizeDelta = new Vector2(76f, 76f);
        var badgeImg = badgeGO.GetComponent<Image>();
        badgeImg.sprite = PlayerBoardDisplay.GetCounterCircleSprite();
        badgeImg.color = new Color(0.1f, 0.75f, 0.25f, 0.8f);
        badgeImg.raycastTarget = false;

        var txtGO = new GameObject("Text", typeof(RectTransform));
        txtGO.transform.SetParent(_overlayCounterBadge, false);
        var txtRect = txtGO.GetComponent<RectTransform>();
        txtRect.anchorMin = Vector2.zero; txtRect.anchorMax = Vector2.one;
        txtRect.offsetMin = Vector2.zero; txtRect.offsetMax = Vector2.zero;
        _overlayCounterText = txtGO.AddComponent<TextMeshProUGUI>();
        _overlayCounterText.alignment = TextAlignmentOptions.Center;
        _overlayCounterText.fontSize = 52;
        _overlayCounterText.color = Color.white;
        _overlayCounterText.raycastTarget = false;
        var outlineMat = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (outlineMat != null) _overlayCounterText.fontSharedMaterial = outlineMat;

        _abilityOverlayRoot.gameObject.SetActive(false);
    }

    private Button CreateOverlayButton(int index)
    {
        var go = new GameObject($"AbilityZone_{index}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.transform.SetParent(_abilityOverlayRoot, false);
        go.transform.SetSiblingIndex(0); // detrás del contador
        var img = go.GetComponent<Image>();
        img.color = Color.white;
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        btn.transition = Selectable.Transition.ColorTint;
        var cb = btn.colors;
        cb.normalColor = new Color(1f, 1f, 1f, 0f);               // invisible en reposo
        cb.highlightedColor = new Color(1f, 0.95f, 0.5f, 0.28f);  // resalta al pasar el mouse
        cb.pressedColor = new Color(1f, 0.95f, 0.5f, 0.45f);
        cb.selectedColor = new Color(1f, 1f, 1f, 0f);
        cb.disabledColor = new Color(0f, 0f, 0f, 0.5f);           // oscurece lo que no se puede usar
        cb.colorMultiplier = 1f;
        cb.fadeDuration = 0.08f;
        btn.colors = cb;

        // Etiqueta de la zona (solo visible en zonas parciales, ver ShowAbilityOverlay)
        var lgo = new GameObject("Label", typeof(RectTransform));
        lgo.transform.SetParent(go.transform, false);
        var lrt = lgo.GetComponent<RectTransform>();
        lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
        lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero;
        var ltxt = lgo.AddComponent<TextMeshProUGUI>();
        ltxt.alignment = TextAlignmentOptions.Center;
        ltxt.fontSize = 34;
        ltxt.color = Color.white;
        ltxt.raycastTarget = false;
        var lmat = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (lmat != null) ltxt.fontSharedMaterial = lmat;
        lgo.SetActive(false);
        return btn;
    }

    /// <summary>Solo el contador sobre la carta (sin zonas de habilidad).</summary>
    private void ShowCounterOnly(CardData item)
    {
        EnsureAbilityOverlay();
        if (_abilityOverlayRoot == null) return;
        foreach (var b in _overlayButtons) if (b != null) b.gameObject.SetActive(false);
        if (_overlayCounterText != null) _overlayCounterText.text = item.counters.ToString();
        if (_overlayCounterBadge != null) _overlayCounterBadge.gameObject.SetActive(true);
        _abilityOverlayRoot.gameObject.SetActive(true);
    }

    private void ShowAbilityOverlay(CardData item, PlayerData owner)
    {
        EnsureAbilityOverlay();
        if (_abilityOverlayRoot == null) return;

        while (_overlayButtons.Count < item.abilities.Count)
        {
            _overlayButtons.Add(CreateOverlayButton(_overlayButtons.Count));
        }

        var gm = GameManager.Instance;
        bool controlled = _copyPick != null || IsLocallyControlled(owner); // Placebo / ? Card: elige quien copia
        for (int i = 0; i < _overlayButtons.Count; i++)
        {
            bool inUse = i < item.abilities.Count;
            _overlayButtons[i].gameObject.SetActive(inUse && controlled && CopyPickAllows(i));
            if (!inUse) continue;

            var ability = item.abilities[i];
            var rt = (RectTransform)_overlayButtons[i].transform;
            // La fracción es desde ARRIBA; los anchors de UI van desde abajo.
            bool hasX = ability.cardRegionRight > ability.cardRegionLeft;
            float zl = hasX ? ability.cardRegionLeft : 0.02f;
            float zr = hasX ? ability.cardRegionRight : 0.95f;
            rt.anchorMin = new Vector2(zl, 1f - ability.cardRegionBottom);
            rt.anchorMax = new Vector2(zr, 1f - ability.cardRegionTop);
            // Zonas que no ocupan todo el ancho (varias habilidades en una fila) muestran su nombre
            var zoneLabel = _overlayButtons[i].GetComponentInChildren<TextMeshProUGUI>(true);
            if (zoneLabel != null)
            {
                zoneLabel.text = ability.label;
                zoneLabel.gameObject.SetActive(zr - zl < 0.8f);
            }
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            _overlayButtons[i].interactable = _copyPick != null || (gm != null && gm.CanActivateAbility(owner, item, i));
            if (gm != null && gm.Chain.IsWindowOpen) Debug.Log($"[CardPreviewUI][DIAG] Zona de habilidad (ventana de cadena abierta): {gm.ExplainAbility(owner, item, i)}, interactable={_overlayButtons[i].interactable}");

            // Habilidades usables EN RESPUESTA a la cadena: resaltadas en verde suave para que se vea dónde hacer click
            var zoneColors = _overlayButtons[i].colors;
            bool glow = _overlayButtons[i].interactable && ability.usableInResponse && gm != null && gm.Chain.IsWindowOpen;
            zoneColors.normalColor = glow ? new Color(0.35f, 1f, 0.45f, 0.2f) : new Color(1f, 1f, 1f, 0f);
            _overlayButtons[i].colors = zoneColors;

            int capturedIndex = i;
            _overlayButtons[i].onClick.RemoveAllListeners();
            _overlayButtons[i].onClick.AddListener(() => HandleAbilityButtonClicked(item, owner, capturedIndex));
        }

        if (_overlayCounterText != null) _overlayCounterText.text = item.counters.ToString();
        // El contador solo se muestra en objetos que usan contadores (The Bone), no en p.ej. el D6.
        bool usesCounters = item.ShowsCounterBadge;
        foreach (var a in item.abilities)
        {
            if (a != null && a.costType == ItemActivationCostType.PayCounters) usesCounters = true;
        }
        if (_overlayCounterBadge != null) _overlayCounterBadge.gameObject.SetActive(usesCounters);
        _abilityOverlayRoot.gameObject.SetActive(true);
    }

    private void ShowAbilityPanel(CardData item, PlayerData owner)
    {
        if (item.abilities != null && item.abilities.Count == 1 && !item.abilities[0].showAsButton)
        {
            ShowSingleAbilityUse(item, owner);
            return;
        }
        if (HasButtonAbilities(item))
        {
            ShowSplitButtons(item, owner);
            return;
        }
        if (HasCardRegions(item))
        {
            ShowAbilityOverlay(item, owner);
            return;
        }
        EnsureAbilityPanel();
        if (_abilityPanelRoot == null) return;

        while (_abilityButtons.Count < item.abilities.Count)
        {
            _abilityButtons.Add(CreateAbilityButton());
        }

        var gm = GameManager.Instance;
        bool controlled = _copyPick != null || IsLocallyControlled(owner); // Placebo / ? Card: elige quien copia
        for (int i = 0; i < _abilityButtons.Count; i++)
        {
            bool inUse = i < item.abilities.Count;
            _abilityButtons[i].gameObject.SetActive(inUse && controlled && CopyPickAllows(i));
            if (!inUse) continue;

            var ability = item.abilities[i];
            bool canUse = gm != null && gm.CanActivateAbility(owner, item, i);
            _abilityButtons[i].interactable = _copyPick != null || canUse;

            string costText = AbilityCostText(ability);
            string label = string.IsNullOrEmpty(ability.label) ? ability.effects?.Count > 0 ? ability.effects[0].GetDescription() : "Usar" : ability.label;
            _abilityButtonLabels[i].text = string.IsNullOrEmpty(costText) ? label : $"{label} ({costText})";

            // Habilidades usables EN RESPUESTA a la cadena: resaltadas en verde suave para que se vea dónde hacer click
            var zoneColors = _overlayButtons[i].colors;
            bool glow = _overlayButtons[i].interactable && ability.usableInResponse && gm != null && gm.Chain.IsWindowOpen;
            zoneColors.normalColor = glow ? new Color(0.35f, 1f, 0.45f, 0.2f) : new Color(1f, 1f, 1f, 0f);
            _overlayButtons[i].colors = zoneColors;

            int capturedIndex = i;
            _abilityButtons[i].onClick.RemoveAllListeners();
            _abilityButtons[i].onClick.AddListener(() => HandleAbilityButtonClicked(item, owner, capturedIndex));
        }

        if (_abilityPanelCountersLabel != null)
        {
            _abilityPanelCountersLabel.text = $"Contadores: {item.counters}";
        }

        _abilityPanelRoot.gameObject.SetActive(true);
    }

    // ---------------------------------------------------------------- Placebo / ? Card: elegir la habilidad copiada en la preview

    private System.Action<int> _copyPick;
    private System.Collections.Generic.HashSet<int> _copyPickAllowed;
    public static bool CopyPickActive => Instance != null && Instance._copyPick != null;
    private bool CopyPickAllows(int i) => _copyPick == null || _copyPickAllowed == null || _copyPickAllowed.Contains(i);

    /// <summary>
    /// Abre la preview de 'item' (p.ej. The Bible) como si se fuera a usar, con solo las habilidades de 'allowed':
    /// el clic en una de ellas la elige (onPick con su índice). Mientras tanto, la preview no se cambia ni se cierra.
    /// </summary>
    public bool BeginCopyAbilityPick(CardData item, System.Collections.Generic.List<int> allowed, System.Action<int> onPick)
    {
        if (item == null || onPick == null) return false;
        CancelCopyPick();
        _copyPickItem = item;
        _copyPickAllowed = new System.Collections.Generic.HashSet<int>(allowed ?? new System.Collections.Generic.List<int>());
        if (!OpenCopyPick(onPick)) { _copyPickItem = null; _copyPickAllowed = null; return false; }
        return true;
    }

    private CardData _copyPickItem;

    /// <summary>Abre (o reabre) la preview de la carta copiada con sus habilidades elegibles.</summary>
    private bool OpenCopyPick(System.Action<int> onPick)
    {
        var item = _copyPickItem;
        _copyPick = null; // para que ShowCardData no se bloquee
        ShowCardData(item, false, null);
        if (!isShowing) return false;
        _copyPick = onPick;
        bool hasAbilities = item.abilities != null && item.abilities.Count > 0 && _copyPickAllowed != null && _copyPickAllowed.Count > 0;
        if (hasAbilities)
        {
            ShowAbilityPanel(item, null);
            if (useButton != null) useButton.gameObject.SetActive(false);
        }
        else if (useButton != null) // objeto de un solo efecto: botón "Usar"
        {
            HideAbilityPanel();
            useButton.gameObject.SetActive(true);
            useButton.interactable = true;
            if (useButtonLabel != null) useButtonLabel.text = "Usar";
            if (useButtonBackground != null && _useButtonDefaultColor != default(Color)) useButtonBackground.color = _useButtonDefaultColor;
        }
        else return false;
        if (attackButton != null) attackButton.gameObject.SetActive(false);
        if (cancelButton != null) cancelButton.gameObject.SetActive(false); // hay que elegir una: no se puede cancelar
        return true;
    }

    /// <summary>La decisión se cerró por otro lado (red, fin del turno): se suelta la preview.</summary>
    public static void CancelCopyPickIfActive() { if (Instance != null) Instance.CancelCopyPick(); }

    private void CancelCopyPick()
    {
        if (_copyPick == null) return;
        _copyPick = null; _copyPickAllowed = null; _copyPickItem = null;
        HidePreview();
    }

    private void HideAbilityPanel()
    {
        if (_abilityPanelRoot != null) _abilityPanelRoot.gameObject.SetActive(false);
        if (_abilityOverlayRoot != null) _abilityOverlayRoot.gameObject.SetActive(false);
        if (_splitRoot != null) _splitRoot.gameObject.SetActive(false);
        _singleAbilityActive = false;
        _pendingAbilityItem = null;
        _pendingAbilityOwner = null;
        _liveItem = null;
        _liveOwner = null;
    }

    /// <summary>
    /// Click en un botón de habilidad del panel multi-habilidad. Mismo criterio que
    /// HandleActivateItemClicked: cliente remoto le pide al servidor, local llama directo.
    /// </summary>
    private void HandleAbilityButtonClicked(CardData item, PlayerData owner, int abilityIndex)
    {
        if (_copyPick != null) // Placebo / ? Card: el clic elige qué habilidad copiar (no la activa)
        {
            var cb = _copyPick;
            _copyPick = null; _copyPickAllowed = null; _copyPickItem = null;
            HidePreview();
            cb(abilityIndex);
            return;
        }
        var gm = GameManager.Instance;
        if (gm == null) return;
        Debug.Log($"[CardPreviewUI][DIAG] Click en habilidad: {gm.ExplainAbility(owner, item, abilityIndex)}, remoto={NetworkPrototypeHelper.IsRemoteClient}");
        if (!gm.CanActivateAbility(owner, item, abilityIndex))
        {
            HidePreview();
            return;
        }

        if (NetworkPrototypeHelper.IsRemoteClient)
        {
            NetworkGameBridge.Instance?.RequestUseAbilityServerRpc(item.cardId, abilityIndex);
        }
        else
        {
            gm.RequestUseAbility(owner, item, abilityIndex);
        }
        HidePreview();
    }

    #endregion
}
