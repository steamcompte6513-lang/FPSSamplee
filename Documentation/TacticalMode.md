# Mode tactique (inspiré Valorant)

Un nouveau mode de jeu `tactical` est disponible pour proposer une expérience FPS round-based:

- 2 équipes: **Attackers** et **Defenders**
- 1 seule vie par manche
- phase de préparation (buy phase), puis round actif
- victoire de manche par élimination de l'équipe adverse (ou timeout en faveur des défenseurs)
- premier à `game.tactical.roundstowin` manches gagne le match

## Activer le mode

Dans la console/config, définir:

```txt
game.modename tactical
```

## Variables de configuration

- `game.tactical.minplayers` (default `2`)
- `game.tactical.buytime` (default `12`)
- `game.tactical.roundlength` (default `95`)
- `game.tactical.postroundtime` (default `6`)
- `game.tactical.roundstowin` (default `7`)

