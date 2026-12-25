using UnityEngine;
using UnityEngine.UI;
using DG.Tweening;
using UnityEngine.EventSystems;

/// <summary>
/// Muestra la carta superior de una pila de descarte (por defecto, Loot) en el tablero/Canvas.
/// Puede renderizar en un Image (UI) o en un SpriteRenderer (mundo). Usa el primero que esté asignado.
/// </summary>
public class DiscardPileUI : MonoBehaviour
{
    [Header("Role")]
    [Tooltip("Marca si este componente representa una pila de descarte (no el mazo de robar)")]
    public bool isDiscardPile = true;
    [Header("Pile Settings")]
    [Tooltip("Tipo de pila de descarte a mostrar")] public CardType pileType = CardType.Loot;

    [Header("Render Targets (UI/Mundo)")]
    [Tooltip("Si se usa UI Canvas, asigna un Image")] public Image uiImage;
    [Tooltip("SpriteRenderer donde dibujar la carta superior (mundo)")] public SpriteRenderer worldRenderer;

    [Header("Background (Mundo opcional)")]
    [Tooltip("Renderer de fondo (p.ej. el 'Square' negro semitransparente)")] public SpriteRenderer backgroundRenderer;
    [Tooltip("Crear automáticamente un hijo 'TopCard' si no hay renderer asignado")] public bool autoCreateTopRenderer = true;
    [Tooltip("Offset de orden para que la carta quede por encima del fondo")] public int sortingOrderOffset = 1;

    [Header("Visuals")]
    [Tooltip("Sprite a mostrar cuando la pila está vacía (opcional)")] public Sprite emptySprite;
    [Tooltip("Mostrar dorso si hay al menos una carta pero no hay sprite frontal")] public Sprite fallbackBackSprite;

    [Header("Fitting")]
    [Tooltip("Ajustar la carta superior al rectángulo del fondo (mundo)")] public bool fitToBackground = true;
    [Tooltip("Factor de relleno dentro del fondo (1 = cubrir exacto, <1 = con margen)")] [Range(0.5f, 1.0f)] public float fitPadding = 0.92f;
    [Tooltip("Mantener proporción (recomendado)")] public bool preserveAspect = true;

    [Header("Sorting Overrides (opcional)")]
    [Tooltip("Forzar capa/orden de render para que la pila quede por debajo de la UI")] public bool overrideSorting = false;
    [Tooltip("Nombre de la Sorting Layer a usar (p.ej. 'Board' o 'Default')")] public string overrideSortingLayerName = "Default";
    [Tooltip("Orden base dentro de la capa (TopCard usará este + offset)")] public int overrideSortingOrderBase = 0;
    [Tooltip("Aplicar también al fondo (Square)")] public bool applyOverrideToBackground = false;

    [Header("Interaction")]
    [Tooltip("Permitir abrir un preview al hacer click en la pila")] public bool enableClickPreview = true;
    [Tooltip("Añadir un BoxCollider2D al objeto de la pila si no existe para recibir clicks")] public bool addColliderIfMissing = true;

    [Header("Hover")]
    [Tooltip("Efecto de hover al pasar el mouse sobre la pila")] public bool enableHover = true;
    [Range(1.0f, 1.2f)] public float hoverScale = 1.05f;
    [Tooltip("Duración del tween de hover")] public float hoverTweenDuration = 0.08f;

    // ---- Modo "elegir esta pila" (The Curse): borde verde pulsante propio, sin teñir el fondo ni tapar la carta ----
    public static System.Action<CardType> PickHandler;   // != null = hay una selección de pila en curso
    public static System.Action PickCancel;
    private bool _pickable;
    private static int _pickFrame = -1;
    private GameObject _pickBorder;
    private static Sprite _frameSprite;

    private static Sprite FrameSprite()
    {
        if (_frameSprite != null) return _frameSprite;
        const int n = 64, th = 3;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                px[y * n + x] = (x < th || y < th || x >= n - th || y >= n - th) ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
        tex.SetPixels32(px); tex.Apply();
        _frameSprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);
        return _frameSprite;
    }

    public void SetPickable(bool on)
    {
        _pickable = on;
        if (_pickBorder != null) { DOTween.Kill(_pickBorder); Destroy(_pickBorder); _pickBorder = null; }
        if (!on || backgroundRenderer == null) return;
        _pickBorder = new GameObject("PickBorder", typeof(SpriteRenderer));
        _pickBorder.transform.SetParent(transform, false);
        // El borde sigue a la carta visible (las de Habitación son horizontales y el fondo es vertical)
        var bs = (worldRenderer != null && worldRenderer.enabled && worldRenderer.sprite != null && worldRenderer.gameObject.activeInHierarchy) ? worldRenderer.bounds : backgroundRenderer.bounds;
        _pickBorder.transform.position = new Vector3(bs.center.x, bs.center.y, transform.position.z);
        var l = transform.lossyScale;
        _pickBorder.transform.localScale = new Vector3(bs.size.x * 1.08f / Mathf.Max(0.0001f, Mathf.Abs(l.x)), bs.size.y * 1.08f / Mathf.Max(0.0001f, Mathf.Abs(l.y)), 1f);
        var sr = _pickBorder.GetComponent<SpriteRenderer>();
        sr.sprite = FrameSprite();
        sr.sortingLayerID = backgroundRenderer.sortingLayerID;
        sr.sortingOrder = backgroundRenderer.sortingOrder + 50;
        sr.color = new Color(0.45f, 1f, 0.5f, 1f);
        sr.DOColor(new Color(0.45f, 1f, 0.5f, 0.35f), 0.6f).SetLoops(-1, LoopType.Yoyo).SetEase(Ease.InOutSine).SetLink(_pickBorder);
    }

    private bool subscribed = false;
    private Vector3 baseTopCardScale = Vector3.one;

    private void Awake()
    {
        EnsureWorldRenderer();
        EnsureColliderForClick();
    }

    private void Start()
    {
        TrySubscribe();
        // Registrar en UIRegistry solamente si es pila de descarte
        if (UIRegistry.Instance != null && isDiscardPile)
        {
            UIRegistry.Instance.RegisterDiscardPile(pileType, this);
        }
    }

    private void OnEnable()
    {
        TrySubscribe();
        // OnDisable la desregistra: sin volver a registrarla aquí, una pila desactivada y reactivada quedaba fuera del registro (no se podía elegir ni refrescar)
        if (UIRegistry.Instance != null && isDiscardPile) UIRegistry.Instance.RegisterDiscardPile(pileType, this);
        RefreshTop();
    }

    private void OnDisable()
    {
        if (GameManager.Instance != null)
        {
            GameManager.Instance.OnCardDiscarded -= HandleCardDiscarded;
        }
        if (UIRegistry.Instance != null && isDiscardPile)
        {
            UIRegistry.Instance.UnregisterDiscardPile(pileType, this);
        }
    }

    private void OnValidate()
    {
        // En el editor, intentar preparar el renderer si falta
        if (!Application.isPlaying)
        {
            EnsureWorldRenderer();
        }
        else
        {
            // Mantener actualizado el registro si cambia el tipo/flag en runtime
            if (UIRegistry.Instance != null)
            {
                if (isDiscardPile)
                    UIRegistry.Instance.RegisterDiscardPile(pileType, this);
                else
                    UIRegistry.Instance.UnregisterDiscardPile(pileType, this);
            }
        }
    }

    private void EnsureWorldRenderer()
    {
        // 1) Asegurar background si no está asignado
        if (backgroundRenderer == null)
        {
            var renderers = GetComponentsInChildren<SpriteRenderer>(true);
            if (renderers != null && renderers.Length > 0)
            {
                if (renderers.Length == 1)
                {
                    backgroundRenderer = renderers[0];
                }
                else
                {
                    // Intentar por nombre
                    foreach (var r in renderers)
                    {
                        if (r != null && r.name.ToLower().Contains("square"))
                        {
                            backgroundRenderer = r;
                            break;
                        }
                    }
                    // Si no encontramos por nombre, elegir el de menor sortingOrder como fondo
                    if (backgroundRenderer == null)
                    {
                        SpriteRenderer min = renderers[0];
                        foreach (var r in renderers)
                        {
                            if (r.sortingOrder < min.sortingOrder) min = r;
                        }
                        backgroundRenderer = min;
                    }
                }
            }
        }

        // 2) Asegurar worldRenderer (TopCard)
        if (worldRenderer == null)
        {
            // Intentar localizar un hijo llamado "TopCard"
            var topChild = transform.Find("TopCard");
            if (topChild != null)
            {
                worldRenderer = topChild.GetComponent<SpriteRenderer>();
            }
        }

        if (worldRenderer == null && backgroundRenderer != null && autoCreateTopRenderer)
        {
            var go = new GameObject("TopCard");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.zero;
            worldRenderer = go.AddComponent<SpriteRenderer>();

            // Asignar sorting según overrides o copiar del fondo
            ApplySortingLayers();
        }

        // 3) Si aún no hay renderer, elegir cualquiera que no sea el fondo como top
        if (worldRenderer == null)
        {
            var renderers = GetComponentsInChildren<SpriteRenderer>(true);
            foreach (var r in renderers)
            {
                if (backgroundRenderer != null && r == backgroundRenderer) continue;
                worldRenderer = r;
                break;
            }
        }
    }

    private void TrySubscribe()
    {
        if (GameManager.Instance == null) return;
        if (subscribed) return;
        GameManager.Instance.OnCardDiscarded -= HandleCardDiscarded; // evitar dobles
        GameManager.Instance.OnCardDiscarded += HandleCardDiscarded;
        subscribed = true;
    }

    private void Update()
    {
        if (PickHandler != null && _pickable && (Input.GetMouseButtonDown(1) || ChatUI.EscPressed())) PickCancel?.Invoke();
        // Clic por posición (no depende del collider: otro objeto encima podía tragarse el clic y la pila no se dejaba elegir)
        if (PickHandler != null && _pickable && Input.GetMouseButtonDown(0) && backgroundRenderer != null && Camera.main != null && _pickFrame != Time.frameCount)
        {
            var wp = Camera.main.ScreenToWorldPoint(Input.mousePosition);
            wp.z = backgroundRenderer.bounds.center.z;
            if (backgroundRenderer.bounds.Contains(wp)) { _pickFrame = Time.frameCount; PickHandler(pileType); return; }
        }
        UpdateBody();
    }

    private void UpdateBody()
    {
        // Si el GameManager aparece tarde, intentar suscribirnos
        if (!subscribed && GameManager.Instance != null)
        {
            TrySubscribe();
            // Refrescar por si se perdieron eventos anteriores
            RefreshTop();
        }
    }

    private void HandleCardDiscarded(PlayerData player, CardData card)
    {
        if (card == null) return;
        // Solo si la carta está de verdad en ESTA pila (antes un Trinket descartado de la mano aparecía, fantasma,
        // en el descarte de Tesoros)
        if (GameManager.Instance != null && !ReferenceEquals(GameManager.Instance.GetTopDiscard(pileType), card)) return;
        // Si el GameManager está suprimiendo el refresco visual (hay una animación en curso), no actualizar aún
        if (GameManager.Instance != null && GameManager.Instance.ShouldSuppressDiscardVisuals(pileType))
        {
            return;
        }
        // Actualizar directamente con la carta recién descartada
        SetSpriteForCard(card);
    }

    /// <summary>
    /// Fuerza actualizar la vista con la carta superior actual de la pila
    /// </summary>
    public void RefreshTop()
    {
        if (GameManager.Instance == null)
        {
            SetSprite(emptySprite);
            return;
        }
        var top = GameManager.Instance.GetTopDiscard(pileType);
        if (top != null)
        {
            SetSpriteForCard(top);
        }
        else
        {
            SetSprite(emptySprite);
        }
    }

    private void SetSpriteForCard(CardData card)
    {
        Sprite front = null;
        // Priorizar referencia directa
        if (card.frontSprite != null)
        {
            front = card.frontSprite;
        }
        // Si no hay referencia directa, intentar por path
        if (front == null && !string.IsNullOrEmpty(card.frontSpritePath))
        {
            front = Resources.Load<Sprite>(card.frontSpritePath);
        }

        if (front != null)
        {
            // Las habitaciones son horizontales; el objeto del descarte viene girado 90°, así que se contra-gira para verlas derechas
            if (pileType == CardType.Room && worldRenderer != null) worldRenderer.transform.rotation = Quaternion.identity;
            SetSprite(front);
            FitTopCardToBackground();
            CaptureBaseTopScale();
        }
        else
        {
            // Fallback: dorso o vacío
            SetSprite(fallbackBackSprite != null ? fallbackBackSprite : emptySprite);
            // No ajustar si no hay carta real
        }
    }

    private void SetSprite(Sprite sprite)
    {
        if (uiImage != null)
        {
            uiImage.sprite = sprite;
            uiImage.enabled = sprite != null;
        }
        if (worldRenderer != null)
        {
            // Aplicar política de sorting en cada actualización de sprite
            ApplySortingLayers();

            worldRenderer.sprite = sprite;
            // No tocar el fondo: solo deshabilitar el top si no hay sprite
            worldRenderer.enabled = sprite != null;
            if (sprite == null)
            {
                ResetHoverScale();
            }
        }
    }

    private void ApplySortingLayers()
    {
        if (worldRenderer == null) return;

        if (overrideSorting)
        {
            // Forzar capa/orden conocidos para mantenernos por debajo de la UI
            worldRenderer.sortingLayerName = overrideSortingLayerName;
            worldRenderer.sortingOrder = overrideSortingOrderBase + sortingOrderOffset;
            if (applyOverrideToBackground && backgroundRenderer != null)
            {
                backgroundRenderer.sortingLayerName = overrideSortingLayerName;
                backgroundRenderer.sortingOrder = overrideSortingOrderBase;
            }
        }
        else if (backgroundRenderer != null)
        {
            // Copiar del fondo y elevar el orden
            worldRenderer.sortingLayerID = backgroundRenderer.sortingLayerID;
            worldRenderer.sortingLayerName = backgroundRenderer.sortingLayerName;
            worldRenderer.sortingOrder = backgroundRenderer.sortingOrder + sortingOrderOffset;
        }
    }

    private void EnsureColliderForClick()
    {
        if (!enableClickPreview || !addColliderIfMissing) return;
        // Usar un collider en el objeto raíz para capturar OnMouseDown fácilmente
        var col = GetComponent<BoxCollider2D>();
        if (col == null)
        {
            col = gameObject.AddComponent<BoxCollider2D>();
        }
        // Ajustar el collider al tamaño del fondo
        if (backgroundRenderer != null)
        {
            // bounds.size está en mundo. Convertimos a espacio local del padre
            Vector2 worldSize = backgroundRenderer.bounds.size;
            Vector3 lossy = transform.lossyScale;
            float sx = Mathf.Approximately(lossy.x, 0f) ? 1f : Mathf.Abs(lossy.x);
            float sy = Mathf.Approximately(lossy.y, 0f) ? 1f : Mathf.Abs(lossy.y);
            col.size = new Vector2(worldSize.x / sx, worldSize.y / sy);
            col.offset = Vector2.zero;
        }
    }

    private void OnMouseDown()
    {
        if (_pickFrame == Time.frameCount) return; // este mismo clic ya eligió una pila
        if (PickHandler != null) { if (_pickable && _pickFrame != Time.frameCount) { _pickFrame = Time.frameCount; PickHandler(pileType); } return; } // selección de pila en curso: el clic elige
        if (PanelMinimizeUtil.IsPointerOverBlockingPanel()) return;
        // Si el puntero está sobre UI, ignorar el click del mundo (p.ej., al pulsar un botón de la preview)
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }
        if (!enableClickPreview) return;
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting)
        {
            // No abrir preview durante targeting
            return;
        }
        if (GameManager.Instance == null || CardPreviewUI.Instance == null) return;
        var top = GameManager.Instance.GetTopDiscard(pileType);
        if (top == null) return;
        // Abre el visor lateral con todas las cartas de la pila (clic en una = su preview en gris); si no existe, preview de la de arriba
        if (DiscardBrowserUI.Instance != null) DiscardBrowserUI.Instance.Toggle(pileType);
        else CardPreviewUI.Instance.ShowCardData(top, grayscale: true);
    }

    private bool _hovered;   // el mouse está encima (la carta de arriba está agrandada a propósito)
    private bool _topFitted; // baseTopCardScale ya es el tamaño ajustado al fondo (no el Vector3.one inicial)

    private void LateUpdate()
    {
        // Red de seguridad: si algo deja la carta de arriba con otro tamaño (p. ej. un tween viejo que terminó después de reajustarla
        // a una carta nueva), vuelve a su tamaño ajustado. Antes podía quedarse enorme tras usar una carta de Loot.
        if (!_topFitted || _hovered || worldRenderer == null || !worldRenderer.enabled) return;
        var t = worldRenderer.transform;
        if (DOTween.IsTweening(t)) return;
        if ((t.localScale - baseTopCardScale).sqrMagnitude > 0.000001f) t.localScale = baseTopCardScale;
    }

    private void OnMouseEnter()
    {
        if (PanelMinimizeUtil.IsPointerOverBlockingPanel()) return;
        if (!enableHover) return;
        if (!_topFitted) return;
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) return;
        if (worldRenderer == null || !worldRenderer.enabled || worldRenderer.sprite == null) return;
        _hovered = true;
        worldRenderer.transform.DOKill();
        worldRenderer.transform.DOScale(baseTopCardScale * hoverScale, hoverTweenDuration).SetEase(Ease.OutQuad);
    }

    private void OnMouseExit()
    {
        _hovered = false;
        if (!enableHover) return;
        if (worldRenderer == null || !_topFitted) return;
        worldRenderer.transform.DOKill();
        worldRenderer.transform.DOScale(baseTopCardScale, hoverTweenDuration).SetEase(Ease.InQuad);
    }

    private void CaptureBaseTopScale()
    {
        if (worldRenderer != null)
        {
            baseTopCardScale = worldRenderer.transform.localScale;
            _topFitted = fitToBackground;
            if (_hovered && enableHover && _topFitted) worldRenderer.transform.localScale = baseTopCardScale * hoverScale;
        }
    }

    private void ResetHoverScale()
    {
        if (worldRenderer != null && _topFitted)
        {
            worldRenderer.transform.DOKill();
            worldRenderer.transform.localScale = baseTopCardScale;
        }
    }

    private void FitTopCardToBackground()
    {
        if (!fitToBackground) return;
        if (worldRenderer == null || backgroundRenderer == null) return;
        if (worldRenderer.sprite == null || backgroundRenderer.sprite == null) return;

        // Tamaños en unidades de mundo (sin escala del objeto)
        Vector2 bgSize = backgroundRenderer.bounds.size; // ya incluye escala del fondo
        Vector2 cardSize = worldRenderer.sprite.bounds.size; // tamaño del sprite sin escala

        if (bgSize.x <= 0f || bgSize.y <= 0f) return;
        if (cardSize.x <= 0f || cardSize.y <= 0f) return;

        // Tamaño que tendría el TopCard con escala local 1 (= cardSize * escala del padre). Se calcula aparte de su escala actual:
        // si estaba a mitad de un tween (hover) o con un tamaño equivocado, el ajuste igual queda exacto.
        var tr = worldRenderer.transform;
        tr.DOKill();
        Vector3 parentLossy = tr.parent != null ? tr.parent.lossyScale : Vector3.one;
        float currentW = cardSize.x * Mathf.Abs(parentLossy.x);
        float currentH = cardSize.y * Mathf.Abs(parentLossy.y);
        if (currentW <= 0f || currentH <= 0f) return;

        // Objetivo con padding
        float targetW = bgSize.x * fitPadding;
        float targetH = bgSize.y * fitPadding;

        float factorX = targetW / currentW;
        float factorY = targetH / currentH;
        float factor = preserveAspect ? Mathf.Min(factorX, factorY) : 1f;

        if (preserveAspect)
        {
            tr.localScale = new Vector3(factor, factor, 1f);
        }
        else
        {
            tr.localScale = new Vector3(factorX, factorY, 1f);
        }
    }
}
