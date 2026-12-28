using System.Collections;
using UnityEngine;

/// <summary>Personajes del lote C: Whore of Babylon (Gimpy), Guppy (Infestation), Dark Judas (Dark Arts), Bum-Bo (Bag-O-Trash).</summary>
public partial class GameManager
{
    internal const int ChoiceSetGimpy = 28; // Gimpy: monedas / lootear / ataque

    /// <summary>Infestation / Gimpy: 'p' lootea 'loot' cartas y, cuando le llegan, descarta 'discard' cartas de Loot. Retiene la cadena.</summary>
    internal void BeginLootThenDiscard(PlayerData p, int loot, int discard)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        StartCoroutine(Busy(LootThenDiscardRoutine(p, loot, discard)));
    }

    private IEnumerator LootThenDiscardRoutine(PlayerData p, int loot, int discard)
    {
        if (loot > 0)
        {
            GiveLootCards(p, loot);
            // DealLootCards arranca su reparto un instante después: se espera a que empiece y a que terminen de llegar las cartas
            float w = 0f;
            while (!LootDealActive && w < 1.5f) { w += GameClock.DeltaTime; yield return null; }
            w = 0f;
            while (LootDealActive && w < 15f) { w += GameClock.DeltaTime; yield return null; }
            yield return new WaitForSeconds(0.2f);
        }
        if (discard > 0 && p.health > 0) yield return DiscardLootCountRoutine(p, discard);
    }

    /// <summary>Gimpy: cada vez que su dueño recibe daño, elige uno (panel con 3 botones: amarillo, azul y rojo).</summary>
    internal void BeginGimpyChoice(PlayerData p, CardData gimpy)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        StartCoroutine(Busy(GimpyRoutine(p, gimpy)));
    }

    private IEnumerator GimpyRoutine(PlayerData p, CardData gimpy)
    {
        // Si ya hay otra elección abierta (o un descarte de Loot pendiente), se espera: abrir la de Gimpy encima reemplazaba
        // la anterior y la partida quedaba esperando una respuesta que ya nadie podía dar
        float w = 0f;
        while ((_cardDecision != null || awaitingLootDiscardSelection) && w < GameClock.NoLimit) { w += GameClock.DeltaTime; yield return null; }
        bool done = false;
        Debug.Log($"[Gimpy] {p.playerName} elige el efecto de Gimpy");
        BeginChoice(p, ChoiceSetGimpy, 0, pick =>
        {
            string src = LogCardName(gimpy != null ? gimpy.cardName : "Gimpy");
            switch (pick)
            {
                case 1:
                    LogGame($"{LogName(p)}: lootea 1 y descarta 1 carta de Loot ({src})");
                    BeginLootThenDiscard(p, 1, 1);
                    break;
                case 2:
                    LogGame($"{LogName(p)}: +2 de ataque hasta el final del turno ({src})");
                    ApplyTarotBuff(p, 2, 0, 0);
                    break;
                default: // 0, o sin respuesta: las monedas
                    LogGame($"{LogName(p)}: gana 2¢ ({src})");
                    ChangePlayerCoins(p, 2);
                    break;
            }
            done = true;
        });
        while (!done && _cardDecision != null) yield return null;
    }
}
