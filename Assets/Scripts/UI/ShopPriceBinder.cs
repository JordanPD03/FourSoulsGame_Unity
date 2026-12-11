using UnityEngine;

/// <summary>Agrega en runtime una ShopPriceLabel a cada slot de la tienda y al mazo de Tesoros. Se adjunta al GameManager.</summary>
public class ShopPriceBinder : MonoBehaviour
{
    private float _nextTry;
    private int _attached;

    private void Update()
    {

        if (Time.unscaledTime < _nextTry) return;
        _nextTry = Time.unscaledTime + 1f;

        foreach (var slot in FindObjectsByType<TreasureSlot>(FindObjectsSortMode.None))
            ShopPriceLabel.Attach(slot.gameObject);
        var deck = FindAnyObjectByType<TreasureDeckUI>();
        if (deck != null) ShopPriceLabel.Attach(deck.gameObject);
        _attached = FindObjectsByType<ShopPriceLabel>(FindObjectsSortMode.None).Length;
        if (_attached >= 2) enabled = false;
    }
}
