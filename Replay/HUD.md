# HUD individual do replay

O arquivo `artifacts/replay-hud.json` usa a mesma demo e os mesmos ticks de `artifacts/replay.json`. O relatório contém atributos e classes de objetos registrados no replay. Ele não identifica qual unidade estava selecionada na tela. Ainda falta uma ligação confirmada entre a partida e cada gravação analisada pelo HelenUI.

## Gerar e verificar

Execute na pasta `dota2-harness`, com `$w` apontando para a pasta reservada pelo Sweet Storage. A geração do HUD usa o arquivo original [replay.json](README.md) como entrada somente para leitura.

~~~powershell
.\Replay\export.ps1 -WorkDir $w -Hud -Probe
.\Replay\export.ps1 -WorkDir $w -Hud -VerifyOnly
~~~

A opção `-Probe` acrescenta uma conferência independente diretamente na demo de teste. Também funciona junto de `-VerifyOnly`. Sem essa opção, a verificação do HUD confere hashes das fontes, estrutura, todos os ticks de herói, casos sintéticos e marcos do fixture. Para outra partida, informe `-MatchId`, `-Timeline` e `-Output` e omita `-Probe`. O relatório não contém imagens, classes de jogador, nomes de pessoas, IDs de conta ou mensagens.

## Formato

O campo `schema` vale `dota2-harness.replay-hud.v1`. A chave comum de partida é o par `matchId` e `sha256`, conferido contra a demo. O relógio em segundos, a vida e a posição continuam no arquivo principal. Cada registro em `heroes` contém `heroId`, `team`, `stats` e `inventory`. Associe o herói por ID e time. Use o tick para consultar as duas séries, pois durante pausas o relógio da partida fica parado.

### Fases e término da partida

Consulte em `gameStates` o último registro com `tick` menor ou igual ao instante desejado. Ele guarda `seconds`, `state`, `name`, `winner`, `ggTeam` e `ggCalled`. Pode haver vários registros com o mesmo estado quando muda o pedido de desistência ou o vencedor. Antes do primeiro registro, a fase é desconhecida. `winner` e `ggTeam` usam 2 para Radiant, 3 para Dire e `null` enquanto não apontam para nenhum dos dois. O primeiro `state` igual a 6 inicia o pós-jogo. Considere os ticks estritamente anteriores para medir a partida.

| Tick | Estado | Evidência no replay |
|---:|---|---|
| 2 | HERO_SELECTION | Primeiro estado disponível |
| 20.038 | STRATEGY_TIME | Estratégia |
| 21.840 | TEAM_SHOWCASE | Apresentação dos times |
| 22.320 | PRE_GAME | Pré-jogo |
| 25.022 | GAME_IN_PROGRESS | Buzina |
| 85.030 | GAME_IN_PROGRESS | `ggTeam` passa a 2 |
| 85.330 | GAME_IN_PROGRESS | `ggCalled` passa a verdadeiro e `winner` a 3, vitória do Dire |
| 85.332 | POST_GAME | `m_flGameEndTime` fica diferente de zero aos 32 min 15,867 s |
| 96.132 | DISCONNECT | Desconexão |

O último estado amostrado antes do pós-jogo é o tick 85.330. A trilha contém 2.083 amostras entre a buzina e o pós-jogo e 926 a partir do pós-jogo. Todas permanecem disponíveis para inspeção. O ouro de Bane, por exemplo, passa de 1.514 no encerramento a 2.901 no fim da gravação. Usar os últimos valores do arquivo como estatísticas finais da partida alteraria o resultado.

### Atributos e inventário

As linhas de `stats` seguem `statColumns`. Cada linha reflete o estado ao final de um tick em que o herói aparece em `replay.json`. Campos indisponíveis ficam em `null`. Não some as mortes ou abates individuais para reconstruir o placar da equipe.

| Índice | Coluna | Origem |
|---:|---|---|
| 0 | tick | Tick de replay, 30 Hz |
| 1 a 3 | kills, deaths, assists | `m_iKills`, `m_iDeaths`, `m_iAssists` da linha do dono em `CDOTA_PlayerResource` |
| 4 e 5 | lastHits, denies | `m_iLastHitCount` e `m_iDenyCount` do registro individual de equipe |
| 6 | gold | Soma de `m_iReliableGold` e `m_iUnreliableGold`, somente quando ambos estão presentes |
| 7 | netWorth | `m_iNetWorth` do registro individual de equipe |
| 8 e 9 | mana, maxMana | `m_flMana` e `m_flMaxMana`, com arredondamento para baixo conforme Heldota |

A série `inventory` guarda `[tick, slots]` no primeiro estado e em cada mudança de classe ou de disponibilidade. Busque o último registro até o tick consultado. Se ainda não existir, o inventário está indisponível. Há seis espaços de uso e três de mochila, na ordem `m_hItems.0000` a `m_hItems.0008`.

- Uma string como `CDOTA_Item_Ward_Dispenser` identifica uma classe de entidade resolvida.
- A string vazia indica um espaço explicitamente vazio no replay.
- `null` indica uma propriedade ausente ou uma referência sem entidade disponível.

As classes não têm equivalência comprovada com os IDs `item_*` do catálogo visual. Mudar a grafia não comprova a identidade. O registro não diferencia duas instâncias da mesma classe no mesmo espaço e não inclui cargas, tempo de recarga ou estoque. Uma alteração de espaço, por si só, não prova que houve uma compra ou venda.

## Cobertura da demo 9059855376

Os dez heróis somam 31.000 amostras individuais com os nove atributos disponíveis. Há 676 estados de inventário, sendo dez iniciais e 666 mudanças, com 86 classes distintas. No tick 22.324, o herói 3 tem `CDOTA_Item_ObserverWard` no espaço de índice 2. No tick 22.326, a classe muda para `CDOTA_Item_Ward_Dispenser`. Ambos os instantes precedem a primeira amostra periódica de atributos desse herói no tick 22.350.

O teste direto compara 810 leituras numéricas e 954 espaços em 11 ticks. Com a conferência das mudanças de fase e do tick imediatamente anterior a cada uma, são 28 ticks distintos. A diferença entre os tempos de início e fim do servidor é 1.935,8662109375 s. Ela coincide com a duração pela contagem de ticks corrigidos por pausas dentro da precisão de 1/1.024 s. Os testes sintéticos incluem campo faltando, valor zero, espaço vazio, referência quebrada e ouro sem uma das parcelas.

## Referências consultadas

O código original do jogo não acompanha o Heldota. A fonte de dados foi a demo local, sem tentar reconstruir regras de jogo. Estes caminhos partem do checkout do Heldota.

- `src/Heldota.Viewer.Core/HeroCards.cs`, métodos `Read` e `SelectedHeroes`, resolvem cada unidade por `m_hSelectedHero`. O relatório valida o vínculo por entidade e usa `m_iTeamSlot` para consultar `CDOTA_DataRadiant` ou `CDOTA_DataDire`.
- `src/Heldota.Calibration/Evaluation/DotaTruthProjector.cs`, métodos `Project` e `Gold`, definem leitura de mana, disponibilidade de ouro e tratamento das referências a itens. Os campos LH, DN e patrimônio são lidos diretamente das propriedades de equipe presentes no arquivo.
- `src/Heldota.EventLog/GameState.cs`, método `Apply`, aplica todas as alterações do tick antes de ler as propriedades. O inventário também acompanha mudanças de referência entre as amostras de atributos.
- `policy/default.json` registra mana atual, saúde e coordenadas a 5 Hz. O HUD gera uma cópia temporária da política que retira apenas a limitação de mana. A política de origem fica intacta. Isso corrigiu 173 leituras de mana em marcos fora da grade de 5 Hz. A linha do tempo principal mantém sua política original.
- `cli/internal/extract/probe.go`, função `Probe`, fornece o segundo caminho de conferência por `Entity.Map`. Não usa o arquivo de eventos intermediário.
- `cli/go.mod` fixa a versão do Manta no commit `87c0551414a1`. Em `dota/dota_shared_enums.pb.go`, a enumeração `DOTA_GameState` define os códigos. A leitura usa `CDOTAGamerulesProxy.m_pGameRules`, campos `m_nGameState`, `m_nGameWinner`, `m_nGGTeam` e `m_bGGCalled`. O teste direto também lê `m_flGameStartTime` e `m_flGameEndTime`.
