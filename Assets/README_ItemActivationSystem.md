# Sistema de Activación de Objetos (Tesoros)

## Resumen

Este sistema maneja los tres tipos de objetos en Four Souls:

1. **Pasivos** - Efectos siempre activos
2. **Activos** - Se cargan al inicio del turno, se "tapean" (rotan 90°) para activar
3. **Activos de Paga** - Siempre cargados, requieren pago para activar

## Tipos de Objetos

### 1. Pasivos (`ItemActivationType.Passive`)

Objetos con efectos permanentes mientras estén en juego.

**Ejemplos**:
- +1 a todas tus tiradas de ataque
- +1 vida máxima
- +1 daño de ataque
- "Cuando un jugador saca 2, róbale una moneda"

**Implementación**:
- Usan `PassiveModifier` para definir efectos
- Los modificadores de stats se aplican al obtener el item
- Los modificadores de dados se consultan al lanzar dados
- Los event triggers se ejecutan cuando ocurre el evento

**Configuración en Inspector**:
```
Item Activation Type: Passive
Passive Modifiers:
  - Modifier Type: Stat Modifier
    Stat Type: Attack Damage
    Modifier Value: +1
```

### 2. Activos (`ItemActivationType.Active`)

Objetos que se cargan al inicio de tu turno y se activan "tapeándolos" (rotar 90°).

**Ejemplos**:
- "Tapea: Roba 3 monedas a un jugador"
- "Tapea: Tira un dado. 1-2: +1 vida, 3-4: +1 daño, 5-6: Lootea 3"
- "Tapea: Elige un jugador, este descarta 2 cartas de loot"

**Flujo**:
1. Al inicio del turno del dueño: `item.isReady = true` (vertical, cargado)
2. Jugador activa el item: `item.isReady = false` (horizontal, tapeado)
3. Se ejecutan los efectos del item
4. Permanece tapeado hasta el siguiente turno

**Configuración en Inspector**:
```
Item Activation Type: Active
Is Passive: false
Effects:
  - (Lista de CardEffect que se ejecutan al activar)
```

### 3. Activos de Paga (`ItemActivationType.PaidActive`)

Objetos siempre cargados que requieren un pago para activar.

**Ejemplos**:
- "Paga 1 loot: Elige un jugador, este descarta 2 loots"
- "Paga 3 monedas: Recarga un objeto tapeado"
- "Paga 1 vida: Lootea 2"

**Tipos de Costo**:
- `DiscardLoot` - Descartar N cartas de loot
- `PayCoins` - Pagar N monedas
- `PayHealth` - Pagar N de vida
- `Custom` - Costo personalizado (implementar en efecto)

**Flujo**:
1. Item siempre está `isReady = true` (vertical)
2. Jugador intenta activar: se verifica que tenga los recursos
3. Se cobra el costo
4. Se ejecutan los efectos
5. Item permanece cargado (no se tapea)

**Configuración en Inspector**:
```
Item Activation Type: Paid Active
Activation Cost Type: Discard Loot
Activation Cost Amount: 1
Effects:
  - (Lista de CardEffect que se ejecutan al activar)
```

## Modificadores Pasivos

### Tipos de Modificadores

#### 1. Stat Modifier
Modifica estadísticas base del jugador.

**Tipos de Stats**:
- `MaxHealth` - Vida máxima (+1 vida)
- `AttackDamage` - Daño de ataque (+1 daño)
- `DiceRoll` - Todas las tiradas de dado (+1 a todos los dados)
- `AttackDiceRoll` - Solo tiradas de ataque (+1 a dados de ataque)
- `LootDiceRoll` - Solo tiradas de loot (+1 a dados de loot)

**Aplicación**:
- Se aplica al obtener el item: `modifier.ApplyStatModifier(player)`
- Se remueve al perder el item: `modifier.RemoveStatModifier(player)`
- Los modificadores de dados se consultan al lanzar: `GetDiceModifier(context)`

#### 2. Event Trigger
Ejecuta un efecto cuando ocurre un evento.

**Campos**:
- `triggerDescription` - Descripción del trigger ("Cuando un jugador saca 2")
- `triggerDiceValue` - Valor que activa (2 = se activa al sacar 2)
- `triggerEffect` - CardEffect a ejecutar

**Implementación futura**:
- GameManager emite eventos de dados con valor
- PassiveModifier escucha eventos y compara valor
- Si coincide, ejecuta `triggerEffect`

## Interfaz Visual

### Representación en Tablero

**Estado de Objetos**:
- **Pasivos**: Siempre verticales, sin indicador de carga
- **Activos Cargados**: Verticales (0° rotación), glow o borde verde
- **Activos Tapeados**: Horizontales (90° rotación), sin glow
- **Activos de Paga**: Verticales, icono de costo visible

### Interacción

**Click en Item**:
1. Si es Pasivo: Muestra preview con descripción
2. Si es Activo y `isReady == true`: Muestra botón "Activar"
3. Si es Activo y `isReady == false`: Muestra "Agotado (se recarga al inicio de tu turno)"
4. Si es Paid Active: Muestra botón "Activar" con costo, valida recursos

**Activación**:
1. Click en "Activar"
2. Si requiere objetivo: Entra en modo targeting
3. Si requiere pago: Cobra recursos
4. Ejecuta efectos
5. Si es Active: Tapea visualmente (rotación 90°, `isReady = false`)

## Recarga de Objetos Activos

**Al inicio del turno** (`ProcessStartTurnEffects`):
```csharp
foreach (var item in player.activeItems)
{
    if (item.itemActivationType == ItemActivationType.Active)
    {
        item.isReady = true;
        // Animar rotación de horizontal a vertical
        RefreshItemVisuals(item);
    }
}
```

## Ejemplo de Configuración

### Pasivo: "+1 Daño"
```
Item Activation Type: Passive
Passive Modifiers:
  [0]
    Modifier Type: Stat Modifier
    Stat Type: Attack Damage
    Modifier Value: 1
```

### Activo: "Roba 3 Monedas"
```
Item Activation Type: Active
Is Passive: false
Effects:
  [0] - StealCoinsEffect
    Amount: 3
    Requires Target: true
    Allowed Targets: Player
```

### Activo de Paga: "Paga 1 Loot: Descarta 2 Loots"
```
Item Activation Type: Paid Active
Activation Cost Type: Discard Loot
Activation Cost Amount: 1
Effects:
  [0] - DiscardCardsEffect
    Amount: 2
    Card Type: Loot
    Requires Target: true
    Allowed Targets: Player
```

## Flujo de Implementación

### Fase 1: Datos y Modelo ✓
- [x] `ItemActivationType` enum
- [x] `ItemActivationCostType` enum
- [x] `PassiveModifier` class
- [x] Extender `CardData` y `CardDataSO`

### Fase 2: Lógica de Modificadores
- [ ] Aplicar/remover modificadores al obtener/perder items
- [ ] Consultar modificadores de dados al lanzar
- [ ] Sistema de event triggers (futuro)

### Fase 3: Activación de Items Activos
- [ ] Validar recursos para Paid Active
- [ ] Cobrar costos
- [ ] Ejecutar efectos de activación
- [ ] Tapear visualmente (rotación 90°)

### Fase 4: Recarga de Items
- [ ] Recargar Active items al inicio del turno
- [ ] Animar rotación vertical
- [ ] Actualizar estado `isReady`

### Fase 5: UI e Interacción
- [ ] Botón "Activar" en preview de items
- [ ] Indicador visual de carga/tapeo
- [ ] Mostrar costo en Paid Active
- [ ] Validación de recursos antes de activar

## Notas de Diseño

- **Pasivos** son automáticos, no requieren interacción
- **Activos** se recargan automáticamente, jugador decide cuándo activar
- **Paid Active** siempre disponibles, jugador decide si pagar el costo
- Los modificadores de dados se aplican en tiempo real al resultado
- Los event triggers requieren sistema de eventos global (implementar después)
