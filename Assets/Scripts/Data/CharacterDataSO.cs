using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// ScriptableObject que define los datos de un personaje jugable
/// </summary>
[CreateAssetMenu(fileName = "New Character", menuName = "Four Souls/Character Data")]
public class CharacterDataSO : ScriptableObject
{
    [Header("Información Básica")]
    public CharacterType characterType;
    public string characterName;
    
    [Header("Sprites")]
    [Tooltip("Sprite de la carta de personaje (frente)")]
    public Sprite characterCardFront;
    
    [Tooltip("Sprite del dorso de la carta de personaje")]
    public Sprite characterCardBack;
    
    [Tooltip("Icono compacto del personaje para paneles de jugador (distinto al sprite de la carta)")]
    public Sprite CharacterIcon;
    
    [Header("Stats Iniciales")]
    public int startingHealth = 2;
    public int startingCoins = 3;
    public int startingAttack = 1;
    [Tooltip("Almas con las que empieza (The Lost: 1). No es una carta: no se puede robar ni destruir")]
    public int startingSouls = 0;
    
    [Header("Objetos Eternos")]
    [Tooltip("Lista de objetos eternos que este personaje comienza con")]
    public List<CardDataSO> eternalItems = new List<CardDataSO>();

    [Tooltip("Flip (The Enigma): personaje del otro lado de la carta. Se voltea al morir; el otro lado no se puede elegir al empezar.")]
    public CharacterDataSO flipSideCharacter;
    
    [Header("Habilidad Especial")]
    [TextArea(3, 5)]
    public string abilityDescription;

    [Header("Variantes")]
    [Tooltip("Otros frentes de la misma carta (Eden): al repartirse se usa uno al azar. Sigue habiendo una sola carta en el mazo")]
    public List<Sprite> alternateFronts = new List<Sprite>();

    [System.NonSerialized] private Sprite _baseFront;
    [System.NonSerialized] private bool _baseSaved;

    public int VariantCount => 1 + (alternateFronts != null ? alternateFronts.Count : 0);

    /// <summary>Usa el frente 'v' (0 = el normal) en esta partida. No cambia el asset guardado: se restaura al salir.</summary>
    public void SetVariant(int v)
    {
        if (!_baseSaved) { _baseFront = characterCardFront; _baseSaved = true; Application.quitting += RestoreBaseFront; }
        Sprite s = _baseFront;
        if (v > 0 && alternateFronts != null && v <= alternateFronts.Count && alternateFronts[v - 1] != null) s = alternateFronts[v - 1];
        characterCardFront = s;
    }

    private void RestoreBaseFront() { if (_baseSaved) characterCardFront = _baseFront; }

    private void OnDisable() { RestoreBaseFront(); }
}
