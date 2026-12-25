using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Una habilidad individual dentro de un objeto con VARIAS habilidades en la misma carta
/// (ej: The Bone: poner contador, gastar 1 para +1 a tirada, gastar 2 para daño, gastar 5
/// para convertirse en alma). Los objetos de una sola habilidad (Blood Lust, Lazarus' Rags)
/// NO usan esto — siguen con los campos únicos de siempre en CardData/CardDataSO
/// (itemActivationType/effects/activationCostType/activationCostAmount).
/// </summary>
[System.Serializable]
public class ItemAbility
{
    /// <summary>Texto a mostrar en el botón de esta habilidad.</summary>
    public string label = "";

    /// <summary>
    /// Active: se tapea al usarse (isReady=false), se recarga como cualquier objeto activo.
    /// PaidActive: siempre disponible, solo depende de poder pagar el costo cada vez.
    /// (Passive no tiene sentido acá — un objeto pasivo no se "usa" desde un botón.)
    /// </summary>
    public ItemActivationType activationType = ItemActivationType.Active;

    public ItemActivationCostType costType = ItemActivationCostType.None;
    public int costAmount = 0;

    /// <summary>
    /// Solo para costo de vida (corazón rojo): el pago SIEMPRE quita vida directamente (ningún escudo ni efecto lo previene).
    /// true = además cuenta como recibir daño para otros efectos ("cada vez que recibas daño": Blood Donation);
    /// false = es solo un pago (Guppy's Paw).
    /// </summary>
    [UnityEngine.Tooltip("Costo de vida: ¿el pago cuenta como recibir daño para otros efectos? (Blood Donation sí; Guppy's Paw no). Nunca se previene.")]
    public bool healthCostCountsAsDamage = false;

    public List<CardEffect> effects = new List<CardEffect>();

    /// <summary>Icono propio del botón (habilidades de habitación como Bomb Bum); null = el del tipo de costo.</summary>
    public Sprite buttonIcon;

    /// <summary>
    /// Zona de esta habilidad dentro de la IMAGEN de la carta, como fracción 0..1 medida desde
    /// el borde SUPERIOR de la imagen (ej: 0.59 a 0.67 = la fila impresa de esa habilidad).
    /// Si todas las habilidades de un objeto la definen (bottom > top), la preview deja hacer
    /// click directamente sobre la carta; si no, usa la lista de botones debajo.
    /// </summary>
    public float cardRegionTop = 0f;
    public float cardRegionBottom = 0f;

    /// <summary>
    /// Límites horizontales opcionales de la zona (fracción 0..1 desde la izquierda). Si no se definen
    /// (right <= left) la zona ocupa casi todo el ancho. Sirve para dividir una misma fila en varias
    /// habilidades (p.ej. Book of Belial: izquierda +1, derecha -1).
    /// </summary>
    public float cardRegionLeft = 0f;
    public float cardRegionRight = 0f;

    /// <summary>
    /// Si true, esta habilidad se muestra como un botón debajo de la carta (partiendo el espacio del
    /// botón "Usar" entre todas las habilidades del objeto) en vez de una zona sobre la imagen.
    /// Solo se usa si TODAS las habilidades del objeto lo piden.
    /// </summary>
    public bool showAsButton = false;
    public Color buttonColor = new Color(0.2f, 0.7f, 0.25f, 1f);

    /// <summary>
    /// Si true, esta habilidad solo se puede usar con la ventana de respuesta a una tirada abierta
    /// (ej: D6 relanza, The Bone suma +1), en el turno de cualquier jugador. Sus efectos deben ser
    /// RollModifierEffect.
    /// </summary>
    public bool usableInResponse = false;

    /// <summary>
    /// Solo con usableInResponse: además de responder en una ventana de la cadena, la habilidad se puede
    /// usar de forma normal en el turno de su dueño (fase de acción), p.ej. Yum Heart (prevenir daño).
    /// </summary>
    public bool usableOutsideResponse = false;
}
