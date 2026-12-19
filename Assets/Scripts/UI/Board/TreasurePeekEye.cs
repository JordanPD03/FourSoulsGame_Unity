using DG.Tweening;
using UnityEngine;

/// <summary>
/// There's Options: ojo encima del mazo de Tesoros, visible solo para el jugador activo que tiene el objeto.
/// Al pulsarlo le muestra la carta de la cima (no entra en la cadena).
/// </summary>
public class TreasurePeekEye : MonoBehaviour
{
    private const float IconFraction = 0.24f; // alto del ojo respecto del alto del mazo
    private SpriteRenderer _deck;
    private SpriteRenderer _sr;
    private bool _shown;
    private float _pressAt = -10f; // animación de "presionado" al hacer clic
    private const float PressDuration = 0.22f;

    public static void Attach(SpriteRenderer deck)
    {
        if (deck == null || deck.transform.Find("PeekEye") != null) return;
        var go = new GameObject("PeekEye");
        go.transform.SetParent(deck.transform, false);
        var eye = go.AddComponent<TreasurePeekEye>();
        eye._deck = deck;
    }

    private void Awake()
    {
        _sr = gameObject.AddComponent<SpriteRenderer>();
        _sr.sprite = Resources.Load<Sprite>("Elementos/icon_eye");
        SetShown(false);
    }

    private void LateUpdate()
    {
        var gm = GameManager.Instance;
        PlayerData me = null;
        if (gm != null)
        {
            me = LocalPlayer(gm);
        }
        bool show = gm != null && _deck != null && _deck.enabled && _sr.sprite != null && gm.CanPeekTreasureTop(me) && !CardPreviewUI.BoardInputLocked;
        if (show != _shown) SetShown(show);
        if (!show) return;

        // En el centro del mazo, con tamaño fijo respecto del mazo (sin heredar su escala)
        var b = _deck.bounds;
        float IconSize = Mathf.Max(0.2f, b.size.y * IconFraction);
        transform.position = new Vector3(b.center.x, b.center.y, _deck.transform.position.z - 0.1f);
        transform.rotation = Quaternion.identity;
        var ps = transform.parent != null ? transform.parent.lossyScale : Vector3.one;
        float s = IconSize / Mathf.Max(0.0001f, _sr.sprite.bounds.size.y);
        float pt = (Time.unscaledTime - _pressAt) / PressDuration;
        bool pressing = pt >= 0f && pt < 1f;
        if (pressing) s *= 1f - 0.22f * Mathf.Sin(pt * Mathf.PI); // se hunde y vuelve
        transform.localScale = new Vector3(s / Mathf.Max(0.0001f, Mathf.Abs(ps.x)), s / Mathf.Max(0.0001f, Mathf.Abs(ps.y)), 1f);
        _sr.sortingLayerID = _deck.sortingLayerID;
        _sr.sortingOrder = _deck.sortingOrder + 6;
        bool hover = MouseOver();
        _sr.color = pressing ? new Color(0.7f, 0.7f, 0.6f) : hover ? new Color(1f, 1f, 0.75f) : Color.white;
    }

    private bool MouseOver()
    {
        if (!_shown || _sr == null || Camera.main == null) return false;
        var wp = Camera.main.ScreenToWorldPoint(Input.mousePosition);
        var c = _sr.bounds.center;
        float r = _sr.bounds.extents.y;
        return (new Vector2(wp.x - c.x, wp.y - c.y)).sqrMagnitude <= r * r;
    }

    /// <summary>Clic sobre el mazo de Tesoros: si cae en el ojo, solo muestra la cima (no compra). true = el clic era del ojo.</summary>
    public static bool HandleDeckClick(Transform deck)
    {
        var t = deck != null ? deck.Find("PeekEye") : null;
        var eye = t != null ? t.GetComponent<TreasurePeekEye>() : null;
        if (eye == null || !eye.MouseOver()) return false;
        eye.Peek();
        return true;
    }

    private void SetShown(bool on)
    {
        _shown = on;
        if (_sr != null) _sr.enabled = on;
    }

    private void Peek()
    {
        if (!_shown || CardPreviewUI.IsPreviewSuppressed()) return;
        _pressAt = Time.unscaledTime;
        var gm = GameManager.Instance;
        var bridge = NetworkGameBridge.Instance;
        if (NetworkPrototypeHelper.IsRemoteClient) { if (bridge != null) bridge.RequestTreasurePeekServerRpc(); }
        else if (gm != null) gm.BeginTreasurePeek(LocalPlayer(gm));
    }

    /// <summary>En red: el jugador de esta pantalla; sin red (pruebas locales): el jugador activo.</summary>
    private static PlayerData LocalPlayer(GameManager gm)
    {
        var bridge = NetworkGameBridge.Instance;
        return bridge != null && bridge.LocalPlayerIndex >= 0 ? gm.GetPlayer(bridge.LocalPlayerIndex) : gm.GetCurrentPlayer();
    }
}
