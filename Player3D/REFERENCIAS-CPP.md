# Dota 2 • procedência da câmera, posição e altura

**Resultado da busca local em 20/12/2026.** Não foi localizado um índice prévio de C++ do Dota 2. Após o inventário, a [análise no Ghidra](CAMERA-CPP.md) conferiu 13 funções do cliente instalado. O renderer usa os valores de projeção encontrados e acompanha o herói escolhido. A equivalência com a trajetória da câmera do jogador continua sem comprovação.

## Evidência da demo

A identidade da demo e o SHA-256 ficam no acervo privado. O Manta indicou build 7045 e tick final 80.874. As leituras abaixo contam callbacks sobre o estado replicado, inclusive repetições. Não são quadros de vídeo, jogadores distintos nem mudanças únicas de cada campo.

| Observação | Resultado desta partida |
|---|---|
| Heróis com os dois campos brutos de Z | 360.023 de 360.023 callbacks de entidades com prefixo `CDOTA_Unit_Hero_`, excluindo remoções |
| Altura pela hipótese de mesma fórmula de X/Y | 7.835 valores entre 0 e 818,3125. Mais frequentes 128 (210.651), 256 (70.599), 0 (23.134) e 384 (16.700) |
| `CDOTAPlayerController.m_flCameraZoomAmount` e `m_bUsingCameraMan` | 0,5 e falso, constantes em 382.129 callbacks |
| `CDOTA_DataRadiant` e `CDOTA_DataDire`, `m_vecDataTeam.0000..0004.m_hCameraTarget` | 16.777.215 constante nos dez índices. Sem alvo individual distinguível |
| `CDOTAPlayerPawn.m_pCameraServices.m_hViewEntity` | 16.777.215 constante em 58.947 callbacks |
| `CDOTAPlayerPawn.CBodyComponent` | Os seis campos de posição aparecem e variam. Os campos soltos `m_vecX` e `m_vecY` ficam em zero. O corpo do pawn é uma pista para estudar o foco, sem validação como posição da câmera |
| `CDOTAPlayerController.m_iCursor.0000` e `.0001` | Intervalos 0–510 e 0–383. Não assumir coordenadas de mundo |
| DEM_UserCmd, svc_UserCmds, UM_CameraTransition e DOTA_UM_MoveCameraToUnit | Nenhuma ocorrência observada nesses quatro canais |

Não extrapolar a ausência de mensagens para outras partidas. Faltam uma gravação pareada da tela e uma relação confirmada entre controlador, pawn e vista para avaliar o foco original.

## Caminho verificado da leitura

1. Em `C:\dev\heldota\cli\go.mod`, a substituição do módulo `github.com/dotabuff/manta` seleciona o fork `github.com/distrohelena/manta` de revisão `87c0551414a14a934c8e44864121b8e598d9722d`. Há checkout em `C:\dev\manta` e cópia no cache Go. Em `parser.go`, NewStreamParser inicializa o leitor. Start processa as mensagens. Em `demo_packet.go`, processDemoPacket separa cada mensagem interna por tipo, tamanho e dados antes da ordenação e do despacho. Em `entity.go`, OnEntity entrega o estado consultado por GetClassName, GetUint32 e GetFloat32.
2. Os arquivos de `C:\dev\manta\dota` são **esquemas protobuf e código gerado**. Em `demo.proto`, DEM_UserCmd=12 contém CDemoUserCmd. Em `netmessages.proto`, svc_UserCmds=76 corresponde a CSVCMsg_UserCommands e CMsgServerUserCmd inclui data, player_slot, server_tick_executed e client_tick. Em `dota_usercmd.proto`, CDota2UserCmdPB define cameraposition_x e cameraposition_y nos campos 4 e 5. A existência desse esquema não garante um comando ou uma posição de câmera na demo. `usermessages.proto` e `dota_usermessages.proto` enumeram os eventos 143 e 596.
3. **Heldota** em `C:\dev\heldota`, HEAD observado `f0467f867696caf60f224b9d1917b7390e4fdaa5`. `cli/internal/extract/extract.go` registra em Run os callbacks onEntity e OnCDemoFileInfo. `policy/default.json` pede `rate:5` e quantização `position` para os seis campos `CBodyComponent.m_cell[XYZ]` e `m_vec[XYZ]`. `src/Heldota.EventLog/HlogReader.cs` e `GameState.cs` reconstroem o estado a partir do HLOG. Não confundir frequência de atualização de entidade, amostragem da política e frequência de apresentação.
4. `src/Heldota.Viewer.Core/WorldPosition.cs`, TryGet e TryAxis, implementam apenas X/Y. Para o valor bruto do Manta vale `128 * cell + vec - 16384`. No HLOG, usar `128 * cell + vec.Integer * LogValue.Step(vec.Scale) - 16384`. `src/Heldota.EventLog/LogValue.cs` define Step como inverso do divisor, 1/8 para Position. Não aplicar essa divisão à leitura bruta. A extensão a Z é uma hipótese sustentada pelos patamares observados. Z é a origem da entidade e pode não coincidir com a altura do terreno.
5. `src/Heldota.Player.Authoring/MapCoordinates.cs`, FromSource, produz `(y, z, x) * 0.0254`. ToSource implementa a inversa. FromExportedGltf preserva os dados já convertidos. Os testes estão em `tests/Heldota.Player.Tests/MapCoordinateTests.cs`. Para o minimapa, `src/Heldota.Viewer/web/src/mapping.ts`, worldToPixel, inverte Y e usa os parâmetros de `assets/dota/map.json`, com origem (−9472, 9472), escala 18,5 e base 1024.
6. Em `player/assets/codebase/player/MapCameraComponent.cs`, CameraPosition orbita Target com eixo Y vertical. Elevação inicial 0,96 rad, distância declarada 700, limite de elevação 0,15 a 1,5 rad. `src/Heldota.Player.Authoring/MapProjectAuthor.cs` substitui a distância inicial chamando FrameMap(0.8f, 1280f/720f). No visualizador desta árvore, `Arena.cs` define yaw inicial −π/2. `Playback.cs` seleciona o ponto do herói ou o enquadramento amplo.
7. A exportação examinada em [Replay/Program.cs](../Replay/Program.cs) gera sete colunas na linha do herói do esquema v1. Ela omite Z, mesmo com dados de Z disponíveis na demo. [Match.cs](Match.cs) inicializa a altura com zero e [Playback.cs](Playback.cs) consulta [Terrain.cs](Terrain.cs), At, que interpola a grade e retorna 5 quando não há peso. Ao incluir altura registrada, distinguir dado ausente de zero e manter fallback separado. Não reinterpretar a altura da origem como altura dos olhos.

## Repetição da medição sem exportar dados

Conferir `git -C C:\dev\manta rev-parse HEAD` e `Get-FileHash` no arquivo indicado. Usar a revisão acima numa sonda Go temporária com módulos já disponíveis, rede desligada e pasta do Sweet Storage. Registrar os callbacks antes de Start. Contar as chamadas de OnCDemoUserCmd, OnCUserMessageCameraTransition e OnCDOTAUserMsg_MoveCameraToUnit. Para a mensagem interna 76, ausente da lista de callbacks deste fork, a verificação usou um overlay Go só no build da sonda. O contador foi colocado em processDemoPacket, imediatamente após readBytesInto, para cada `t == 76`. O checkout ficou intacto.

No callback de entidade, ignorar `op.Flag(manta.EntityOpDeleted)`. Para cada herói ler `e.GetUint32("CBodyComponent.m_cellZ")` e `e.GetFloat32("CBodyComponent.m_vecZ")`. Quando os dois campos existem, incrementar o histograma de `float32(cell)*128 + vec - 16384`. Para cada classe e propriedade de câmera da tabela contar os valores distintos retornados por Get. A sonda reteve contagens em memória, sem persistir dados individuais, comandos ou mensagens.

## Inventário de C++ e ferramentas

- `git -C C:\dev\heldota ls-files '*.cpp' '*.cc' '*.h' '*.hpp' '*.c'` encontrou somente três testes próprios em `tests/native`, VersionedMaterialBindingsTest.cpp, VulkanRetainedTraceTest.cpp e VulkanSnapshotIntegrationTest.cpp. O checkout do servidor em `~/dev/heldota` contém esses mesmos três nomes.
- As ferramentas observadas foram Kuna 1.1022 e Ghidra 12.2. As reservas temporárias e os projetos de outros jogos ficam fora do repositório.
- Em `C:\dev\helprojs\demake-harness\output\private\decomp-20261218`, os projetos C# `estudo\ghidra\Compare.csproj` e `crosscheck\chuvadebala\entrega\tools\KunaUiReceipt\KunaUiReceipt.csproj` pertencem ao fluxo de conferência desses outros jogos. Não identifiquei neles uma base do Dota 2.
- Limites da busca por nomes e referências em Heldota, Helworks, Helprojs, ferramentas e no Linux privado. Parte dos diretórios de staging de Gevo recusou leitura no Windows e `/opt` recusou leitura no Linux. A busca não prova inexistência de outro índice fora dos locais legíveis.
