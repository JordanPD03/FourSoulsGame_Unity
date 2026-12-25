using UnityEngine;
using UnityEngine.EventSystems;
using DG.Tweening;

/// <summary>
/// Slot de tesoro en la tienda (SOLO world-space con SpriteRenderer).
/// Se coloca en el tablero fuera de Canvas.
/// </summary>
public class TreasureSlot : MonoBehaviour
{
    [Header("Visual (World Space)")]
    public SpriteRenderer treasureRenderer;
    public Sprite emptySlotSprite;
    public SpriteRenderer baseSlotRenderer;

    [Header("Sizing")]
    public bool autoFitSprite = true;
    public Vector2 maxWorldSize = new Vector2(1.2f, 1.7f);
    [Range(0f, 0.3f)]
    public float fitPaddingPercent = 0.05f;

    [Header("Hover Animation")]
    public bool hoverScaleEnabled = true;
    public float hoverScaleFactor = 1.08f;
    public float hoverTween = 0.15f;
    
    private CardData currentTreasure;
    private int slotIndex = -1;
    private BoxCollider2D clickCollider;
    private Vector3 fittedScale = Vector3.one;

    public System.Action<int> OnClicked;

    private void Awake()
    {
        clickCollider = GetComponent<BoxCollider2D>();
        if (clickCollider == null)
        {
            clickCollider = gameObject.AddComponent<BoxCollider2D>();
            clickCollider.isTrigger = false;
        }
        UpdateColliderFromVisual();
    }

    public void SetIndex(int index) => slotIndex = index;
    public int GetIndex() => slotIndex;
    public CardData GetTreasure() => currentTreasure;
    public bool HasTreasure() => currentTreasure != null;

    public void SetTreasure(CardData treasure, GameObject cardGO = null)
    {
        // Carta nueva en este espacio (no la misma que ya estaba): sale del mazo de Tesoros boca abajo y se da vuelta al llegar
        bool isNew = treasure != null && (currentTreasure == null || (currentTreasure != treasure && currentTreasure.cardId != treasure.cardId));
        currentTreasure = treasure;
        
        if (treasure != null)
        {
            Sprite front = treasure.frontSprite;
            if (front == null && !string.IsNullOrEmpty(treasure.frontSpritePath))
                front = Resources.Load<Sprite>(treasure.frontSpritePath);

            if (treasureRenderer != null)
            {
                treasureRenderer.sprite = front;
                treasureRenderer.color = Color.white;
                
                if (baseSlotRenderer != null)
                {
                    treasureRenderer.sortingLayerID = baseSlotRenderer.sortingLayerID;
                    treasureRenderer.sortingOrder = baseSlotRenderer.sortingOrder + 1;
                }
                
                if (autoFitSprite) FitSpriteToBounds();
                if (isNew && front != null) CardDealFx.Deal(treasureRenderer.transform, treasureRenderer, DeckType.Treasure);
            }
            
            if (baseSlotRenderer != null) baseSlotRenderer.sprite = null;
        }
        else
        {
            if (baseSlotRenderer != null && emptySlotSprite != null)
                baseSlotRenderer.sprite = emptySlotSprite;
            
            if (treasureRenderer != null)
            {
                if (baseSlotRenderer != null)
                    treasureRenderer.sprite = null;
                else
                {
                    treasureRenderer.sprite = emptySlotSprite;
                    treasureRenderer.color = new Color(1f, 1f, 1f, 0.5f);
                }
                treasureRenderer.transform.localScale = Vector3.one;
                fittedScale = Vector3.one;
            }
        }
        
        UpdateColliderFromVisual();
    }

    public void ClearTreasure()
    {
        currentTreasure = null;
        
        if (baseSlotRenderer != null && emptySlotSprite != null)
            baseSlotRenderer.sprite = emptySlotSprite;
        
        if (treasureRenderer != null)
        {
            if (baseSlotRenderer != null)
                treasureRenderer.sprite = null;
            else
            {
                treasureRenderer.sprite = emptySlotSprite;
                treasureRenderer.color = new Color(1f, 1f, 1f, 0.5f);
            }
            treasureRenderer.transform.localScale = Vector3.one;
            fittedScale = Vector3.one;
        }
        
        UpdateColliderFromVisual();
    }

    public void RefitVisual()
    {
        if (autoFitSprite) FitSpriteToBounds();
        UpdateColliderFromVisual();
    }

    /// <summary>Tamaño relativo del espacio (1 = original; menos cuando la tienda tiene más espacios que los de la escena).</summary>
    public float sizeFactor = 1f;
    public void SetSizeFactor(float f) { sizeFactor = Mathf.Clamp(f, 0.1f, 1f); RefitVisual(); }

    private void FitSpriteToBounds()
    {
        if (treasureRenderer == null || treasureRenderer.sprite == null) return;

        Vector2 targetWorldSize = maxWorldSize * sizeFactor; // tamaño fijo en el mundo: se achica con la fila
        if (baseSlotRenderer != null && baseSlotRenderer.sprite != null)
        {
            var b = baseSlotRenderer.bounds;
            targetWorldSize = new Vector2(b.size.x, b.size.y);
        }

        if (fitPaddingPercent > 0f)
        {
            float scale = Mathf.Max(0.0f, 1f - (fitPaddingPercent * 2f));
            targetWorldSize *= scale;
        }

        var sprite = treasureRenderer.sprite;
        float ppu = Mathf.Max(1f, sprite.pixelsPerUnit);
        var rect = sprite.rect;
        Vector2 cardLocalSize = new Vector2(rect.width / ppu, rect.height / ppu);

        var lossy = treasureRenderer.transform.lossyScale;
        var selfLocal = treasureRenderer.transform.localScale;
        Vector3 parentScale = new Vector3(
            lossy.x / Mathf.Max(0.0001f, selfLocal.x),
            lossy.y / Mathf.Max(0.0001f, selfLocal.y),
            lossy.z / Mathf.Max(0.0001f, selfLocal.z)
        );
        Vector2 cardWorldSize = new Vector2(
            cardLocalSize.x * Mathf.Abs(parentScale.x),
            cardLocalSize.y * Mathf.Abs(parentScale.y)
        );

        if (cardWorldSize.x <= 0f || cardWorldSize.y <= 0f) return;

        float sx = targetWorldSize.x / cardWorldSize.x;
        float sy = targetWorldSize.y / cardWorldSize.y;
        float s = Mathf.Min(sx, sy);

        fittedScale = new Vector3(s, s, 1f);
        treasureRenderer.transform.localScale = fittedScale;
    }

    private void UpdateColliderFromVisual()
    {
        if (clickCollider == null) return;

        Vector2 targetWorldSize = maxWorldSize * sizeFactor;
        if (baseSlotRenderer != null && baseSlotRenderer.sprite != null)
        {
            var b = baseSlotRenderer.bounds;
            targetWorldSize = new Vector2(b.size.x, b.size.y);
        }
        else if (treasureRenderer != null && treasureRenderer.sprite != null)
        {
            var b = treasureRenderer.bounds;
            targetWorldSize = new Vector2(b.size.x, b.size.y);
        }

        var lossy = transform.lossyScale;
        Vector2 localSize = new Vector2(
            targetWorldSize.x / Mathf.Max(0.0001f, Mathf.Abs(lossy.x)),
            targetWorldSize.y / Mathf.Max(0.0001f, Mathf.Abs(lossy.y))
        );

        clickCollider.offset = Vector2.zero;
        clickCollider.size = localSize;
    }

    private void OnMouseDown()
    {
        if (PanelMinimizeUtil.IsPointerOverBlockingPanel()) return;
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) return; // eligiendo un objetivo (The Devil): el clic lo toma la selección, no la compra
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            return;

        if (!HasTreasure())
        {
            if (CardPreviewUI.Instance != null) 
                CardPreviewUI.Instance.HidePreview();
            return;
        }

        if (OnClicked != null)
            OnClicked.Invoke(slotIndex);
        else
        {
            if (CardPreviewUI.IsPreviewSuppressed()) return;
            
            if (CardPreviewUI.Instance != null)
                CardPreviewUI.Instance.ShowShopTreasure(currentTreasure, slotIndex);
        }
    }

    private bool _hovered;

    private void LateUpdate()
    {
        // Red de seguridad: fuera del hover y sin animaciones, la carta de la tienda siempre queda en su tamaño ajustado
        // (antes, tras usar una carta de Loot, podía quedarse enorme hasta pasarle el mouse)
        if (_hovered || !autoFitSprite || currentTreasure == null || treasureRenderer == null || !treasureRenderer.enabled) return;
        var t = treasureRenderer.transform;
        if (fittedScale == Vector3.zero || DOTween.IsTweening(t)) return;
        if ((t.localScale - fittedScale).sqrMagnitude > 0.000001f) t.localScale = fittedScale;
    }

    private void OnMouseEnter()
    {
        if (PanelMinimizeUtil.IsPointerOverBlockingPanel()) return;
        if (!hoverScaleEnabled || treasureRenderer == null) return;
        _hovered = true;
        treasureRenderer.transform.DOKill();
        treasureRenderer.transform.DOScale(fittedScale * hoverScaleFactor, hoverTween).SetEase(Ease.OutSine);
    }

    private void OnMouseExit()
    {
        _hovered = false;
        if (treasureRenderer == null) return;
        
        treasureRenderer.transform.DOKill();
        treasureRenderer.transform.DOScale(fittedScale, hoverTween).SetEase(Ease.OutSine);
    }
}