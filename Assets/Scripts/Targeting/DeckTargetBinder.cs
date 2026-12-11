using UnityEngine;

/// <summary>
/// Convierte los tres mazos del tablero (MazoLoot, MazoTesoros, MazoEnemigos) en objetivos seleccionables
/// (TargetType.Deck), para cartas como Sleight of Hand que piden elegir un mazo. Los añade en runtime para no
/// tocar la escena. Se adjunta al GameManager.
/// </summary>
public class DeckTargetBinder : MonoBehaviour
{
    private void Start()
    {
        Bind("MazoLoot", DeckType.Loot);
        Bind("MazoTesoros", DeckType.Treasure);
        Bind("MazoEnemigos", DeckType.Monster);
        Bind("MazoSalas", DeckType.Room);
    }

    private static void Bind(string objectName, DeckType deck)
    {
        var go = GameObject.Find(objectName);
        if (go == null)
        {
            Debug.LogWarning($"[DeckTargetBinder] No se encontró el objeto '{objectName}' (mazo {deck}); no se podrá elegir como objetivo.");
            return;
        }
        if (go.GetComponent<SpriteRenderer>() == null) return; // WorldTargetable lo exige; no agregar un renderer vacío
        var wt = go.GetComponent<WorldTargetable>();
        if (wt == null) wt = go.AddComponent<WorldTargetable>();
        wt.targetType = TargetType.Deck;
        wt.deckType = deck;
        wt.enableHoverEffect = false;
    }
}
