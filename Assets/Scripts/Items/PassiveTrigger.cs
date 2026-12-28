using System.Collections.Generic;
using UnityEngine;

/// <summary>Eventos del juego que pueden disparar el efecto pasivo de un objeto (p.ej. un Trinket).</summary>
public enum TriggerEvent
{
    OnGainCoins = 0,   // el dueño ganó monedas (ctx.amount = cantidad)
    OnStartOfTurn = 1, // empieza el turno del dueño
    OnAttackRoll = 2,  // el dueño tira un dado de ataque
    OnTakeDamage = 3,  // el dueño iba a recibir daño (ctx.amount = daño): reemplazo, el daño se retiene hasta decidir la cantidad final (ctx.applyGain)
    OnOtherPlayerDeath = 4, // otro jugador murió
    OnDealCombatDamage = 5, // el dueño causó daño de combate a un monstruo (Brimstone)
    OnAnyPlayerDeath = 6,   // murió CUALQUIER jugador (también el dueño), antes de pagar las penalizaciones (Bloody Penny)
    OnAnyRoll = 8,          // CUALQUIER jugador tiró un dado (ctx.amount = resultado, ctx.isAttackRoll). Para efectos globales de monstruos en un espacio atacable
    OnEndOfTurn = 9,        // termina el turno de su dueño (maldiciones como Curse of Greed)
    OnDeclareAttack = 10,   // el dueño declara un ataque (Bob's Brain)
    OnOwnerDeath = 11,      // murió el dueño, antes de pagar las penalizaciones (Baby Haunt)
    OnWouldDie = 7,         // el dueño iba a morir: reemplazo (Broken Ankh); ctx.amount = daño, ctx.applyGain(daño final)
    OnRollMade = 12,        // CUALQUIER jugador acaba de tirar (antes de resolverse la tirada; ctx.amount = cara del dado, ctx.roller). Dad's Lost Coin
    OnItemActivated = 13,   // el dueño activó un objeto (↷ o $) (Shiny Rock)
    OnMonsterDied = 14,     // murió un monstruo (cualquiera, lo mate quien lo mate) (The Midas Touch)
    OnAttackRollResolved = 15, // se resolvió una tirada de ataque del dueño (Bob's Brain: después de cada tirada de ataque)
    OnHurtOnAttackRoll1 = 17, // el dueño recibió daño de combate de un monstruo o jugador con una tirada de ataque de 1 (Pink Eye). ctx.attackTarget = monstruo, ctx.roller = jugador
    OnSameRollTwice = 18,   // un jugador tiró el mismo resultado dos veces seguidas en un mismo turno (Fruitcake: recarga esto). ctx.amount, ctx.roller
    OnAttackMiss = 19,      // el dueño falló una tirada de ataque (contra un monstruo, Gus o un jugador) (Tape Worm)
    OnOwnRoll = 16,         // el dueño tira un dado (cualquier tirada). Con AddToRollEffect es un bufo instantáneo (Cancer: +1 a tu primera tirada cada turno)
}

/// <summary>
/// Efecto pasivo de un objeto: cuando ocurre 'trigger' para su dueño, el efecto entra SOLO en la cadena como un eslabón
/// de tipo Trigger (no se puede cancelar con Butter Bean). Si 'oncePerTurn', tras usarse se marca con una X roja hasta
/// que empiece el siguiente turno (de cualquier jugador).
/// </summary>
[System.Serializable]
public class PassiveTrigger
{
    public TriggerEvent trigger = TriggerEvent.OnGainCoins;
    [Tooltip("Solo una vez por turno: queda marcado con una X roja hasta el inicio del turno de su dueño")]
    public bool oncePerTurn = false;
    [Tooltip("Solo se dispara durante el turno de su dueño (p.ej. Poker Chip, Curved Horn)")]
    public bool onlyOnOwnTurn = false;
    [Tooltip("Solo OnGainCoins: es un REEMPLAZO (\"en lugar de ganar X...\"). La ganancia original se retiene hasta que el efecto decide la cantidad final (Poker Chip)")]
    public bool replacesGain = false;
    [Tooltip("Solo OnAnyRoll: resultado exacto que lo activa (0 = cualquiera)")]
    public int rollValueFilter = 0;
    [Tooltip("Solo OnAnyRoll: solo tiradas de ATAQUE en combate")]
    public bool attackRollOnly = false;
    [Tooltip("Solo OnAnyRoll: solo las tiradas que hace su dueño (Ipecac)")]
    public bool onlyOwnRolls = false;
    [Tooltip("Solo se dispara si el objeto tiene al menos N contadores (0 = siempre). Bum-Bo! nivel 1")]
    public int minCounters = 0;
    [Tooltip("Solo OnTakeDamage: también se dispara si ese daño mata a su dueño (Curse of the Tower: cualquier instancia de daño)")]
    public bool evenIfLethal = false;
    public List<CardEffect> effects = new List<CardEffect>();
    [Tooltip("Texto corto que se muestra en la cadena")]
    public string description = "";
}

/// <summary>Datos del suceso que dispara un trigger (p.ej. cuántas monedas se ganaron).</summary>
public class TriggerContext
{
    public int amount;
    /// <summary>OnAnyRoll / OnRollMade: quién tiró el dado.</summary>
    public PlayerData roller;
    /// <summary>OnAnyRoll: era una tirada de ataque en combate.</summary>
    public bool isAttackRoll;
    /// <summary>OnAnyRoll de ataque: el monstruo atacado (los monstruos con "el jugador atacante..." solo reaccionan si es él).</summary>
    public CardData attackTarget;
    /// <summary>OnTakeDamage: el daño mató a su dueño (solo se disparan los efectos con evenIfLethal).</summary>
    public bool lethal;
    /// <summary>Solo en reemplazos: aplica la ganancia FINAL de monedas que decidió el efecto (la original se retuvo).</summary>
    public System.Action<int> applyGain;
}
