# Player entity core

`PlayerEntity` owns shared runtime identity, team, health, invulnerability and death state.
`PlayerStatsDefinition` is the typed JSON model. Each Champion stores a JSON TextAsset under
`Assets/Champions/<Champion>/Data/` and assigns it to `PlayerEntity.championConfigJson`.
The model contains `hp`, `ad`, `ap`, `armor`, `magicArmor`, `moveSpeed`, `attackSpeed` and `attackRange`.
Hsin also has `walkSpeed` and `sprintSpeed` for its separate movement gaits, and `attackRange` set to `2.5`m.
`attackSpeed` is a multiplier (`1` is standard speed). Hsin currently has `ad: 243`,
`ap: 0`, `armor: 23` and `magicArmor: 15` in its champion config.

Champion scripts own input, animation, abilities and hit detection. They pass the final
damage amount to the target's shared entity API. For example, Hsin hitbox or animation-event
code can call:

```csharp
var target = hit.collider.GetComponentInParent<PlayerEntity>();
hsinCombat.ApplyScaledAbilityDamage(
    target, baseDamage, adRatio, PlayerDamageType.Physical, "Hsin.BasicAttack");
```

The common entity applies the target's matching resistance using the League of Legends mitigation
formula, clamps health, blocks damage while invulnerable and raises health/damage/death events.
Physical abilities can scale from `ad`,
magical abilities from `ap`; timing and ability base damage stay in the Champion folder.
The raw scaled damage formula is `baseDamage + (ad or ap) * statRatio`. Physical damage uses
`rawDamage * 100 / (100 + armor)` when armor is nonnegative; negative armor uses
`rawDamage * (2 - 100 / (100 - armor))`. Magical damage uses the same formulas with
`magicArmor`, and true damage bypasses resistance. The calculated result is rounded to the
nearest whole point because this project stores health as an integer.
