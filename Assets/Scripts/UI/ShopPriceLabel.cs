using TMPro;
using UnityEngine;

/// <summary>
/// Icono de moneda + precio sobre una carta de la tienda o sobre el mazo de Tesoros (como los iconos de los monstruos).
/// Muestra el precio real para el jugador activo (10, o 5 con Blessing of Steam, en verde). Se agrega en runtime con ShopPriceBinder.
/// Si Resources/Elementos/coin_icon no existe, usa Icon_Small_WhiteOutline_Coin.
/// </summary>
public class ShopPriceLabel : MonoBehaviour
{
    private static Sprite s_coin;

    private SpriteRenderer _icon;
    private TextMeshPro _text;
    private SpriteRenderer _anchorRenderer;
    private Collider2D _anchorCollider;
    private TreasureSlot _slot; // null si es el mazo
    private int _lastPrice = int.MinValue;
    private float _textW = 0.3f;

    public static void Attach(GameObject target)
    {
        if (target == null || target.GetComponentInChildren<ShopPriceLabel>(true) != null) return;
        var go = new GameObject("PriceLabel");
        go.transform.SetParent(target.transform, false);
        var l = go.AddComponent<ShopPriceLabel>();
        l._anchorCollider = target.GetComponent<Collider2D>();
        l._anchorRenderer = target.GetComponent<SpriteRenderer>();
        l._slot = target.GetComponent<TreasureSlot>();
    }

    private static Sprite LoadCoin()
    {
        if (s_coin == null) s_coin = Resources.Load<Sprite>("Elementos/coin_icon");
        if (s_coin == null) s_coin = Resources.Load<Sprite>("Elementos/Icon_Small_WhiteOutline_Coin");
        return s_coin;
    }

    private void Awake()
    {
        var iconGO = new GameObject("Icon");
        iconGO.transform.SetParent(transform, false);
        _icon = iconGO.AddComponent<SpriteRenderer>();
        _icon.sprite = LoadCoin();

        var textGO = new GameObject("Price");
        textGO.transform.SetParent(transform, false);
        _text = textGO.AddComponent<TextMeshPro>();
        _text.alignment = TextAlignmentOptions.MidlineLeft;
        _text.textWrappingMode = TextWrappingModes.NoWrap;
        _text.rectTransform.pivot = new Vector2(0f, 0.5f);
        _text.fontStyle = FontStyles.Bold;
        _text.fontSize = 6f;
        _text.rectTransform.sizeDelta = new Vector2(4f, 1.2f);
        _text.color = Color.white;
        var mat = _text.fontMaterial;
        mat.EnableKeyword(ShaderUtilities.Keyword_Outline);
        mat.SetColor(ShaderUtilities.ID_OutlineColor, Color.black);
        mat.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.3f);
        _text.UpdateMeshPadding();
    }

    private void LateUpdate()
    {
        var gm = GameManager.Instance;
        bool visible = gm != null && (_slot == null || _slot.HasTreasure());
        if (_icon != null) _icon.enabled = visible;
        if (_text != null) _text.enabled = visible;
        if (!visible) return;

        // Posición: centrada sobre el borde superior de la carta/mazo, a escala fija en mundo
        Bounds b;
        if (_slot != null && _slot.treasureRenderer != null && _slot.treasureRenderer.enabled && _slot.treasureRenderer.sprite != null) b = _slot.treasureRenderer.bounds; // sigue a la carta, también al hacer hover (se agranda)
        else if (_anchorCollider != null) b = _anchorCollider.bounds;
        else if (_anchorRenderer != null) b = _anchorRenderer.bounds;
        else b = new Bounds(transform.parent.position, Vector3.one);
        float iconSize = 0.8f;
        const float gap = 0.08f;
        float total = iconSize + gap + _textW; // ancho del grupo icono + número, centrado sobre la carta
        transform.position = new Vector3(b.center.x, b.max.y + iconSize * 0.7f, 0f);
        transform.rotation = Quaternion.identity;
        var ps = transform.parent != null ? transform.parent.lossyScale : Vector3.one;
        transform.localScale = new Vector3(1f / Mathf.Max(0.0001f, Mathf.Abs(ps.x)), 1f / Mathf.Max(0.0001f, Mathf.Abs(ps.y)), 1f); // tamaño fijo en mundo, sin heredar la escala de la carta

        if (_icon != null && _icon.sprite != null)
        {
            float s = iconSize / Mathf.Max(0.0001f, _icon.sprite.bounds.size.y);
            _icon.transform.localScale = new Vector3(s, s, 1f);
            _icon.transform.localPosition = new Vector3(-total * 0.5f + iconSize * 0.5f, 0f, 0f);
            if (_anchorRenderer != null) { _icon.sortingLayerID = _anchorRenderer.sortingLayerID; _icon.sortingOrder = _anchorRenderer.sortingOrder + 5; }
            else _icon.sortingOrder = 50;
        }
        _text.transform.localPosition = new Vector3(-total * 0.5f + iconSize + gap, 0f, 0f);
        var mr = _text.GetComponent<MeshRenderer>();
        if (mr != null) mr.sortingOrder = _icon != null ? _icon.sortingOrder + 1 : 51;

        int price = gm.GetTreasurePrice(gm.GetCurrentPlayer(), fromDeck: _slot == null);
        if (price != _lastPrice)
        {
            _lastPrice = price;
            _text.text = price.ToString();
            _text.ForceMeshUpdate();
            _textW = Mathf.Max(0.2f, _text.textBounds.size.x);
            _text.color = price < GameManager.BaseTreasurePrice ? new Color(0.55f, 1f, 0.6f) : Color.white;
        }
    }
}
