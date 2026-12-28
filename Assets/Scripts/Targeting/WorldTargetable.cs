using UnityEngine;
using DG.Tweening;

/// <summary>
/// Componente para objetos del mundo (con SpriteRenderer) que pueden ser objetivo de cartas.
/// Usa Collider2D y OnMouseDown en lugar del sistema de eventos UI.
/// </summary>
[RequireComponent(typeof(SpriteRenderer))]
public class WorldTargetable : MonoBehaviour
{
    [Header("Target Info")]
    public TargetType targetType;
    public int playerIndex = -1; // Para jugadores en el mundo (si aplica)
    public DeckType deckType = DeckType.Loot; // Para objetivos de mazo (TargetType.Deck)
    
    [Header("Monster Info")]
    public CardData monsterCardUI; // Referencia al CardData del monstruo (si es un slot de monstruo)

    /// <summary>Frame en que un doble clic lanzó un ataque a un jugador (para que la vista previa de la carta no se abra encima).</summary>
    public static int AttackClickFrame = -1;

    private SpriteRenderer spriteRenderer;
    private BoxCollider2D boxCollider;
    private bool isInteractable = true;
    private bool isHighlighted = false;
    public bool IsHighlighted => isHighlighted;
    private Color colorBeforeHighlight = Color.white;
    private bool isRegistered = false;

    private Color originalColor;
    private Vector3 baseScale; // escala base a la que volver en hover/highlight off

    [Header("Highlight Settings")]
    public Color highlightColor = new Color(1f, 1f, 0.5f, 1f); // Amarillo claro
    public float highlightScaleMultiplier = 1.1f;

    [Header("Hover Settings")]
    public bool enableHoverEffect = true;
    public float hoverScaleMultiplier = 1.05f;
    public float hoverAnimationDuration = 0.2f;
    private bool isHovering = false;

    [Header("Targeting Mode Animation")]
    [Tooltip("Animar con pulso cuando estás en modo targeting")]
    public bool enableTargetingPulse = true;
    public float targetingPulseScale = 1.08f;
    public float targetingPulseDuration = 0.6f;
    private Tween targetingPulseTween;

    [Header("Borde verde brillante (selección)")]
    public bool useGlowBorder = true;
    public Color glowColor = new Color(0.55f, 1f, 0.6f, 1f);
    [Range(0.02f, 0.2f)] public float glowMargin = 0.07f; // grosor del borde (fracción del lado menor)
    private SpriteRenderer glowRenderer;
    private Tween glowTween;

    // Double click detection
    [Header("Click Settings")]
    public float doubleClickThreshold = 0.25f;
    private float lastClickTime = -999f;

    private void Awake()
    {
        // Buscar SpriteRenderer en este GO o en hijos
        spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer == null)
        {
            spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        }
        originalColor = spriteRenderer.color;
        
        // Capturar la escala base SOLO al inicio (no cambiarla después)
        baseScale = transform.localScale;

        // Auto-añadir collider si no existe
        boxCollider = GetComponent<BoxCollider2D>();
        if (boxCollider == null)
        {
            boxCollider = gameObject.AddComponent<BoxCollider2D>();
        }

        // Ajustar tamaño/offset del collider al sprite
        FitColliderToSprite();
    }    private void OnEnable()
    {
        TryRegister();
    }

    /// <summary>Cambia la escala "de reposo" a la que vuelven el resaltado y el hover (si la escala del objeto la define otro script).</summary>
    public void SetBaseScale(Vector3 s) { baseScale = s; }

    /// <summary>Solo TargetType.Item: índice de este objeto en la lista de opciones de la selección en curso (ItemBoardPicker).</summary>
    [System.NonSerialized] public int pickIndex = -1;

    private void OnDestroy()
    {
        // Si se destruye resaltado (selección de objeto cerrada por tiempo/respuesta), no dejar el tinte ni el pulso en la carta
        if (isHighlighted)
        {
            if (targetingPulseTween != null && targetingPulseTween.IsActive()) targetingPulseTween.Kill();
            if (spriteRenderer != null) spriteRenderer.color = colorBeforeHighlight;
            if (this != null && transform != null) { transform.DOKill(); transform.localScale = baseScale; }
        }
        if (glowRenderer != null) Destroy(glowRenderer.gameObject);
    }

    private void OnDisable()
    {
        if (isRegistered && TargetingManager.Instance != null)
        {
            TargetingManager.Instance.Unregister(this);
        }
        isRegistered = false;
        if (glowRenderer != null) glowRenderer.gameObject.SetActive(false);
    }

    private void OnValidate()
    {
        // En editor, intentar ajustar el collider si hay cambios
        if (boxCollider == null) boxCollider = GetComponent<BoxCollider2D>();
        if (spriteRenderer == null) spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer == null) spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        FitColliderToSprite();
    }

    private void Update()
    {
        // Registrar tardíamente si el TargetingManager aparece después
        if (!isRegistered && TargetingManager.Instance != null)
        {
            TryRegister();
        }
    }

    private void OnMouseDown()
    {
        if (PanelMinimizeUtil.IsPointerOverBlockingPanel()) return;
        // Si estamos en modo targeting, procesar como objetivo
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting)
        {
            // Verificar permiso por tipo (más robusto que depender del estado visual de highlight)
            if (!TargetingManager.Instance.IsTargetTypeAllowed(this.targetType)) return;
            TargetingManager.Instance.TargetClicked(this);
            return;
        }

        // Si no estamos en targeting, y es un monstruo, mostrar preview
        if (targetType == TargetType.Monster)
        {
            // Si el GameManager está esperando elegir un slot para colocar un overlay desde el mazo, confirmar aquí
            var gmSel = GameManager.Instance;
            if (gmSel != null && gmSel.IsAwaitingDeckOverlayPlacement())
            {
                MonsterSlot selSlot = GetComponentInParent<MonsterSlot>();
                if (selSlot != null)
                {
                    if (NetworkPrototypeHelper.IsRemoteClient)
                    {
                        // La colocación real (y el combate que sigue) los resuelve el servidor;
                        // acá solo se manda el índice elegido y se limpia la UI local de espera,
                        // sin mutar el MonsterSlotManager de este cliente directamente (eso
                        // dejaría el slot desincronizado del resto de las pantallas).
                        var slotsList = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
                        int slotIdx = slotsList != null ? slotsList.IndexOf(selSlot) : -1;
                        if (slotIdx >= 0)
                        {
                            NetworkGameBridge.Instance?.SubmitDeckOverlaySlotServerRpc(slotIdx);
                        }
                        gmSel.ClearLocalDeckOverlayPendingUIOnly();
                    }
                    else
                    {
                        gmSel.ConfirmDeckOverlayPlacement(selSlot);
                    }
                    return;
                }
            }

            // Buscar el MonsterSlot asociado a este objeto
            MonsterSlot slot = GetComponentInParent<MonsterSlot>();
            if (slot != null && slot.CurrentMonster != null && CardPreviewUI.Instance != null)
            {
                // Detección de doble clic para atacar/continuar combate
                float now = Time.unscaledTime;
                bool isDouble = (now - lastClickTime) <= doubleClickThreshold;
                lastClickTime = now;

                var gm = GameManager.Instance;
                if (gm != null && NetworkPrototypeHelper.IsMyTurn())
                {
                    var player = gm.GetCurrentPlayer();
                    if (isDouble)
                    {
                        if (NetworkPrototypeHelper.IsRemoteClient)
                        {
                            if (gm.IsInCombatSlot(slot))
                            {
                                NetworkGameBridge.Instance?.RequestCombatRollServerRpc();
                                return;
                            }
                            var slotsList = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
                            int slotIdx = slotsList != null ? slotsList.IndexOf(slot) : -1;
                            if (slotIdx >= 0)
                            {
                                if (gm.SlotCannotBeAttacked(slot, hint: true)) return; // Stoney
                                NetworkGameBridge.Instance?.RequestAttackServerRpc(slotIdx);
                                return;
                            }
                        }

                        // Si ya estamos en combate con este slot, solicitar siguiente tirada
                        if (gm.IsInCombatSlot(slot))
                        {
                            gm.RequestCombatRollNext(slot);
                            return;
                        }
                        // Si no, intentar iniciar combate rápidamente (si es legal)
                        if (player != null && !gm.CanPerformAction(player, "Attack") && gm.GetCurrentPhase() == GamePhase.Action && gm.GetRemainingAttacks(player) <= 0)
                            gm.PlayDeniedFor(null); // sin ataques disponibles: buzz
                        if (player != null && gm.CanPerformAction(player, "Attack"))
                        {
                            bool started = gm.BeginCombat(player, slot);
                            if (started)
                            {
                                // Primera doble pulsación: iniciar combate y lanzar inmediatamente la primera tirada
                                gm.RequestCombatRollNext(slot);
                                return;
                            }
                        }
                    }
                }

                // Fallback: abrir preview si no fue doble clic o no se pudo iniciar/continuar combate
                CardPreviewUI.Instance.ShowMonster(slot);
            }
        }
        // Battle Royale: doble clic sobre la carta de otro jugador = atacarlo
        if (targetType == TargetType.Player && playerIndex >= 0)
        {
            float t = Time.unscaledTime;
            bool dbl = (t - lastClickTime) <= doubleClickThreshold;
            lastClickTime = t;
            if (dbl) TryAttackThisPlayer();
        }
    }

    /// <summary>Battle Royale: ataca al jugador de esta carta si es legal (en red, lo valida el servidor).</summary>
    private void TryAttackThisPlayer()
    {
        var gm = GameManager.Instance;
        if (gm == null || !NetworkPrototypeHelper.IsMyTurn() || !gm.IsBattleRoyaleActive) return;
        var attacker = gm.GetCurrentPlayer();
        var target = gm.GetPlayer(playerIndex);
        if (attacker == null || target == null || attacker == target || target.health <= 0) return;
        if (NetworkPrototypeHelper.IsRemoteClient)
        {
            NetworkGameBridge.Instance?.RequestAttackPlayerServerRpc(playerIndex);
        }
        else if (!gm.AttackPlayer(attacker, target)) return;
        AttackClickFrame = Time.frameCount;
        if (CardPreviewUI.Instance != null) CardPreviewUI.Instance.HidePreview();
    }

    private void OnMouseEnter()
    {
        if (PanelMinimizeUtil.IsPointerOverBlockingPanel()) return;
        if (!enableHoverEffect) return;
        
        bool inTargeting = (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting);
        
        // Solo hacer hover si es un monstruo y no estamos en modo targeting
        if (targetType == TargetType.Monster && !inTargeting)
        {
            isHovering = true;
            transform.DOKill();
            // NO modificar baseScale, solo aplicar el hover sobre ella
            transform.DOScale(baseScale * hoverScaleMultiplier, hoverAnimationDuration).SetEase(Ease.OutQuad);
        }
    }

    private void OnMouseExit()
    {
        if (!enableHoverEffect) return;
        
        if (isHovering)
        {
            isHovering = false;
            transform.DOKill();
            
            // Volver SIEMPRE a baseScale original (sin modificarla)
            transform.DOScale(baseScale, hoverAnimationDuration).SetEase(Ease.OutQuad);
        }
    }


    private static Sprite s_glowSprite;

    /// <summary>Marco suave y claro (9-slice) que se estira alrededor del objeto.</summary>
    private static Sprite GetGlowSprite()
    {
        if (s_glowSprite != null) return s_glowSprite;
        const int N = 32, B = 12;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        for (int y = 0; y < N; y++)
        {
            for (int x = 0; x < N; x++)
            {
                float d = Mathf.Min(Mathf.Min(x, N - 1 - x), Mathf.Min(y, N - 1 - y)); // distancia al borde exterior
                float a = Mathf.Clamp01(d / B);          // 0 en el borde exterior -> 1 hacia dentro
                a = a * a * (3f - 2f * a);               // suavizado
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        }
        tex.Apply();
        s_glowSprite = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 32f, 0, SpriteMeshType.FullRect, new Vector4(B, B, B, B));
        return s_glowSprite;
    }

    /// <summary>Borde verde claro que brilla (alfa pulsante) detrás del objeto mientras es un objetivo elegible.</summary>
    private void UpdateGlowBorder(bool on)
    {
        if (glowTween != null && glowTween.IsActive()) glowTween.Kill();
        glowTween = null;
        if (!on || !useGlowBorder || spriteRenderer == null || spriteRenderer.sprite == null)
        {
            if (glowRenderer != null) glowRenderer.gameObject.SetActive(false);
            return;
        }
        if (glowRenderer == null)
        {
            var go = new GameObject("TargetGlow");
            go.transform.SetParent(spriteRenderer.transform, false);
            glowRenderer = go.AddComponent<SpriteRenderer>();
            glowRenderer.sprite = GetGlowSprite();
            glowRenderer.drawMode = SpriteDrawMode.Sliced;
        }
        glowRenderer.gameObject.SetActive(true);
        glowRenderer.transform.localPosition = Vector3.zero;
        glowRenderer.transform.localRotation = Quaternion.identity;
        glowRenderer.transform.localScale = Vector3.one;
        var size = spriteRenderer.sprite.bounds.size;
        float margin = Mathf.Min(size.x, size.y) * glowMargin;
        glowRenderer.size = new Vector2(size.x + margin * 2f, size.y + margin * 2f);
        glowRenderer.sortingLayerID = spriteRenderer.sortingLayerID;
        glowRenderer.sortingOrder = spriteRenderer.sortingOrder - 1; // detrás: solo asoma como borde
        var c = glowColor; c.a = 1f;
        glowRenderer.color = c;
        var gr = glowRenderer;
        glowTween = DOTween.To(() => gr.color.a, a => { var col = gr.color; col.a = a; gr.color = col; }, 0.45f, 0.5f)
            .SetLoops(-1, LoopType.Yoyo).SetEase(Ease.InOutSine).SetLink(gr.gameObject);
    }
    /// <summary>
    /// Resalta el objeto (cambia color y escala)
    /// </summary>
    public void Highlight(bool highlight)
    {
        SafeFx.SettleColor(spriteRenderer); // un destello a medias (daño, curación...) no debe quedar como "color normal"
        if (highlight && !isHighlighted && spriteRenderer != null) colorBeforeHighlight = spriteRenderer.color;
        bool wasHighlighted = isHighlighted;
        isHighlighted = highlight;
        UpdateGlowBorder(highlight);

        // Cancelar animaciones previas
        transform.DOKill();
        if (targetingPulseTween != null && targetingPulseTween.IsActive())
        {
            targetingPulseTween.Kill();
            targetingPulseTween = null;
        }

        if (highlight)
        {
            spriteRenderer.color = highlightColor;
            // NO modificar baseScale, aplicar highlight sobre la escala base original
            transform.DOScale(baseScale * Mathf.Min(highlightScaleMultiplier, 1.04f), 0.2f).SetEase(Ease.OutQuad);
            
            // Añadir pulso si está habilitado
            if (enableTargetingPulse)
            {
                targetingPulseTween = transform.DOScale(baseScale * Mathf.Min(highlightScaleMultiplier, 1.04f) * Mathf.Min(targetingPulseScale, 1.03f), targetingPulseDuration)
                    .SetEase(Ease.InOutSine)
                    .SetLoops(-1, LoopType.Yoyo);
            }
        }
        else
        {
            spriteRenderer.color = wasHighlighted ? colorBeforeHighlight : originalColor;
            // Volver SIEMPRE a baseScale original
            transform.DOScale(baseScale, 0.2f).SetEase(Ease.OutQuad);
        }
    }

    /// <summary>
    /// Controla si el objeto puede ser clickeado
    /// </summary>
    public void SetInteractable(bool interactable)
    {
        // Mantener siempre el collider activo para permitir preview fuera de targeting.
        // Guardamos el estado por si en el futuro se requiere lógica adicional.
        isInteractable = interactable;
    }

    /// <summary>
    /// Construye la selección de objetivo para este objeto
    /// </summary>
    public TargetSelection BuildSelection()
    {
        var selection = new TargetSelection
        {
            targetType = this.targetType
        };

        switch (targetType)
        {
            case TargetType.Player:
                if (playerIndex >= 0 && GameManager.Instance != null)
                {
                    selection.targetPlayer = GameManager.Instance.GetPlayer(playerIndex);
                }
                break;

            case TargetType.Monster:
                selection.targetMonsterCard = monsterCardUI;
                break;

            case TargetType.Deck:
                selection.targetDeck = deckType;
                break;

            case TargetType.DiscardPile:
                selection.targetIndex = pickIndex; // solo DiscardPileBoardPicker lo usa (índice de la pila); el resto lo ignora
                break;

            case TargetType.Item:
                selection.targetIndex = pickIndex;
                break;
        }

        return selection;
    }

    /// <summary>
    /// Obtiene el tipo de objetivo
    /// </summary>
    public TargetType GetTargetType()
    {
        return targetType;
    }

    private void TryRegister()
    {
        if (TargetingManager.Instance == null) return;
        TargetingManager.Instance.Register(this);
        isRegistered = true;
    }

    /// <summary>Usa 'sr' como la carta de este objetivo (resaltado y collider). Para objetos con varios sprites hijos (slot de la tienda).</summary>
    public void UseRenderer(SpriteRenderer sr)
    {
        if (sr == null) return;
        spriteRenderer = sr;
        originalColor = sr.color;
        if (boxCollider == null) boxCollider = GetComponent<BoxCollider2D>();
        FitColliderToSprite();
    }

    private void FitColliderToSprite()
    {
        if (spriteRenderer == null || boxCollider == null) return;

        // bounds en espacio de mundo
        var bounds = spriteRenderer.bounds;
        var sizeWorld = bounds.size;
        var centerWorld = bounds.center;

        // Convertir a espacio local del collider (este transform)
        Vector3 lossy = transform.lossyScale;
        float sx = Mathf.Approximately(lossy.x, 0f) ? 1f : lossy.x;
        float sy = Mathf.Approximately(lossy.y, 0f) ? 1f : lossy.y;
        Vector2 sizeLocal = new Vector2(sizeWorld.x / sx, sizeWorld.y / sy);
        Vector2 centerLocal = transform.InverseTransformPoint(centerWorld);

        boxCollider.size = sizeLocal;
        boxCollider.offset = centerLocal;
    }
}
