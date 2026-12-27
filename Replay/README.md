# Timeline local de replay

A [cronologia do HUD](HUD.md) complementa esta linha do tempo com K/D/A, LH/DN, mana, ouro, patrimônio e inventário em `artifacts/replay-hud.json`. O script permite validar os dois arquivos separadamente.

## Oito partidas locais de dezembro

O lote lê os arquivos de dez dígitos começando por `915` na pasta `F:\steam\steamapps\common\dota 2 beta\game\dota\replays`. Cada replay é lido diretamente. A partir de `dota2-harness`, com a reserva do Sweet Storage em `$w`, use os comandos abaixo para gerar e conferir os relatórios.

~~~powershell
.\Replay\export-batch.ps1 -WorkDir $w -CommonHeroes
.\Replay\export-batch.ps1 -WorkDir $w -VerifyOnly
~~~

A execução compila o exportador uma vez. Cada partida recebe um único log de eventos temporário, com mana registrada a cada mudança. A linha do tempo é validada e publicada em `artifacts/matches/<id>/replay.json` assim que disponível. O HUD da mesma partida usa o mesmo log em `replay-hud.json`. A falha de uma partida não interrompe as outras. Os arquivos já publicados são conservados. Se o conteúdo diferir, escolha outra pasta com `-OutputDir` para a nova edição. O modo `-VerifyOnly` confere as gravações e os relatórios sem refazer a extração.

O lote inicial do build 7045 contém oito partidas, 23.399 amostras de estado, 910 eventos, 223.150 registros individuais e 4.373 estados de inventário. O catálogo do Heldota ainda não tem o ID 150. Em duas dessas partidas, a referência de seleção do herói 150 aponta para uma entidade `CDOTA_Unit_Hero_Bex`. A linha do tempo preserva a chave provisória `hero_150`.

### Altura das posições

`artifacts/matches/<id>/replay-z.json` contém `matchId`, o `sha256` da demo e `frames` com linhas `[tick, heroId, zSource]`. Confira a identidade e o hash antes de unir os dados em memória. Para cada linha de herói, procure o par `(snapshot.tick, linha[0])` e use a altura em `linha[7]` ou `null` se ausente. Zero é válido. O arquivo `replay.json` v1 continua com sete colunas. Todas as 223.150 posições XY do lote inicial têm altura. Na partida de teste, o herói 90 tem Z igual a 128 no tick 7474.

O exportador aplica os eventos até o tick da amostra, inclusive, e confirma a correspondência de cada herói e de suas coordenadas XY com `HeroCards.Read` e `WorldPosition.TryGet`. Para a altura, reproduz `Heldota.Viewer.Core/WorldPosition.cs`, função `TryAxis`, com `CBodyComponent.m_cellZ` inteiro e `CBodyComponent.m_vecZ` fixo. O cálculo em unidades Source é `cellZ * 128 + vecZ.Integer * LogValue.Step(vecZ.Scale) - 16384`. A regra `rate:5` do HLOG limita as atualizações de XYZ. A altura pode representar a última posição conhecida, inclusive após a morte. Não a interprete como a altitude do terreno.

Para gerar ou conferir uma partida usando o diretório de logs impresso por `export-batch.ps1`, execute o trecho abaixo na pasta `dota2-harness`. Use o caminho da reserva de trabalho em `$w` e o diretório de logs em `$logs`. Compile o exportador atual se o lote foi gerado por uma versão anterior. A saída existente é comparada byte por byte e preservada.

~~~powershell
$env:TEMP = $env:TMP = $env:DOTNET_CLI_HOME = $w
$env:DOTNET_PROCESSOR_COUNT = '2'
$id = $env:HELDOTA_REPLAY_ID
if (!$id) { $id = (Get-Content -LiteralPath './private/replay-id.txt' -Raw).Trim() }
$destino = ".\artifacts\matches\$id"
& ..\Invoke-QuietTask.ps1 {
    dotnet build .\Replay\ReplayExport.csproj -c Release -m:1 --disable-build-servers --artifacts-path "$w\build" -p:NuGetAudit=false *> "$w\build.log"
    if ($LASTEXITCODE) { throw "Confira $w\build.log" }
    dotnet "$w\build\bin\ReplayExport\release\ReplayExport.dll" --heights "$logs\$id.hlog" "$destino\replay.json" "$destino\replay-z.json" *> "$w\heights-$id.log"
    if ($LASTEXITCODE) { throw "Confira $w\heights-$id.log" }
    Get-Content "$w\heights-$id.log"
}
~~~

### Associação opcional de heróis

`-CommonHeroes` usa apenas os logs do lote atual. A rotina compara os dez participantes de cada partida internamente em dois instantes, na buzina e 900 ticks depois. Confere o registro individual de `CDOTA_PlayerResource.m_vecPlayerData` com `m_vecDataTeam` da equipe indicada por `m_iTeamSlot`, e o herói selecionado via `m_hSelectedHero` e `m_nSelectedHeroID`. Exige oito listas completas, sem duplicações, estáveis em ambos os instantes e com exatamente um participante em comum. Isso comprova uma presença recorrente sem identificar a pessoa.

O arquivo `artifacts/matches/common-heroes.json` contém somente a versão do formato e, para cada partida, o identificador da partida, o ID do herói e o hash da demo. Confira o hash da partida antes de usar a associação. Os dados pessoais usados no cruzamento não são impressos nem exportados.

A gravação `C:\dev\heldota\fixtures\9059855376.dem` corresponde à partida 9059855376, build 6966. O extrator confirmou o ID interno e o SHA-256 `04599916898adc3324ee491cc6bd6f0fdde5f9453a9689293e2bbf46cb297fdd`. O replay é independente dos dois vídeos do HelenUI. As calibrações disponíveis não confirmam uma correspondência.

## Reproduzir ou conferir

Na pasta `dota2-harness`, use o SDK .NET 10 e uma reserva do Sweet Storage em `$w`.

~~~powershell
.\Replay\export.ps1 -WorkDir $w
.\Replay\export.ps1 -WorkDir $w -VerifyOnly
~~~

A primeira execução lê a demo, roda o extrator Heldota e publica `artifacts/replay.json`. O log binário, os logs de execução e o build ficam na reserva. A segunda execução confere o JSON publicado e sua origem sem refazer a extração. Para outro checkout passe `-HeldotaRoot`. Para outra demo numérica em `fixtures` use `-MatchId` junto com `-Output` em uma pasta separada. A série pressupõe heróis únicos na partida e dois times de jogo.

## Como ler os dados

| Campo | Significado |
|---|---|
| `matchId`, `sha256`, `gameBuild` | Identificador da partida como string, hash da demo inteira e versão registrada |
| `ticksPerSecond`, `hornTick`, `lastTick` | Frequência de 30 Hz, buzina e último tick da demo |
| `roster` | Lista de `heroId`, `team` e chave canônica `name`. Radiant é 2 e Dire é 3 |
| `map` | Limites da projeção, eixo Y crescente para cima. Para tela, inverta Y |
| `snapshots` | Estado no fim de cada tick amostrado, com `tick`, `seconds`, `radiant`, `dire` e `heroes` |
| `events` | Eventos selecionados em ordem, com `tick`, `seconds`, `kind` e `team` |
| `pauses` | Cada intervalo `(startTick, endTick]` congela o relógio. Um fim nulo estende a pausa até o fim do replay |

O índice dos estados segue os ticks do replay. Há uma amostra por segundo de vídeo equivalente e amostras adicionais nas pausas, nos eventos, nas mudanças de placar e na buzina. Procure o estado pelo tick. Durante uma pausa, vários ticks compartilham o mesmo relógio. Os segundos anteriores à buzina são negativos e não corrigem pausas do draft.

Cada linha de `heroes` contém `[heroId, x, y, hp, maxHp, alive, level]`. Os valores ausentes aparecem como `null`. A lista pode ficar vazia antes da seleção. Para a indicação de morte use `alive`. A demo pode registrar vida positiva no instante da morte ou vida maior que o máximo por um tick. Preserve esses dados e limite a barra na exibição. As posições vêm do estado da entidade e podem representar a última posição antes da morte.

Em `HeroDeath` e `BuildingKill`, `team` é o time da vítima ou da estrutura. Em `RoshanKill` e `FirstBlood` é o time atacante. Em `Buyback` é o time da recompra. O valor 0 significa desconhecido. Não some os eventos de morte para deduzir o placar. A demo contém 63 mortes de heróis e o contador de equipe termina em 13 × 49. Aegis e glifo não têm marcadores no leitor desta versão.

## Conferências da partida

- 3.846 estados, dos quais 3.009 desde a buzina, todos esses com os dez heróis, posições, vida, nível e placar.
- Primeira morte no tick 24.932, três segundos antes da buzina no tick 25.022. Hoodwink continua morta na buzina.
- Pausa entre os ticks 65.986 e 68.220. O Dire vence no tick 85.330 e o [pós-jogo](HUD.md#fases-e-término-da-partida) começa no 85.332, aos 32 min 15,867 s. A gravação continua até o tick 113.080, com relógio calculado de 47 min 40,8 s.
- 84 marcadores incluindo 18 estruturas, Roshan no tick 74.230 e uma recompra no tick 84.676.
- A validação rejeita campos inesperados no documento, discrepâncias de relógio, pausas inconsistentes, saltos acima de um segundo e divergências de hash. Para esta demo, também verifica os marcos de referência do Heldota.

## Referências de implementação

A fonte de evidência é a demo local. O código-fonte original do jogo não está presente neste checkout de ferramentas. A exportação só lê telemetria registrada. Os caminhos abaixo são relativos ao Heldota.

- `cli/internal/extract/extract.go`, `Run` e callback `OnCDemoFileInfo`, com `policy/default.json`. A identidade vem de `GetGameInfo().GetDota().GetMatchId()`.
- `src/Heldota.EventLog`, `HlogReader.Open/Read`, `GameState.Apply` e `GameClock.GetTimeline`. O primeiro valor não nulo de `m_pGameRules.m_flGameStartTime` marca a buzina e `m_pGameRules.m_bGamePaused` define as pausas.
- `src/Heldota.Calibration/Evaluation/DotaTruthProjector.cs`, `ReadScoreTimeline` e `Project` leem `CDOTATeam.m_iHeroKills`.
- `src/Heldota.Viewer.Core`, `HeroCards.Read`, `Liveness.IsDead`, `WorldPosition.TryGet` e `MajorEvents.Extract`. Use apenas os campos enumerados no esquema. O relatório exclui dados de conta, mensagens, caminhos locais, objetos gráficos e texto livre.
- `src/Heldota.Viewer/web/src/mapping.ts` e metadados em `assets/dota/map.json` e `assets/dota/heroes.json`. Referências de teste em `StateFixtureTests`, `TrackFixtureTests` e `FixtureParityTests`.
