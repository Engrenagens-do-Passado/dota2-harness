# Dota 2 · revisão local do HelenUI

## Replays na Helengine

Para selecionar a partida local, defina `HELDOTA_REPLAY_ID` ou grave os dez dígitos em `private/replay-id.txt`. Sem seleção, o atalho 3D abre a lista. As marcas de tempo abaixo descrevem a gravação usada no teste. Outra partida pode ter eventos em momentos diferentes.

A opção `Comparar.ps1 -Replay3D` inicia o painel no tick 6024 com Keeper of the Light selecionado. Use **▶** para reproduzir, **Helengine 3D** para alternar a partir do mapa e **⛶** para ampliar. [Renderer DX9, fontes da câmera e testes](Player3D/README.md).

## Partidas pessoais

Abra [Replays](http://127.0.0.1:8797/#replay) e escolha uma partida. O menu lista as extrações locais por ID decrescente e mantém a demo de referência separada. O primeiro abate no tick 7474 da gravação local abre a visão do Keeper of the Light. A partida é representada por dados de posição, vida, placar, eventos e inventário. Não há vídeo dessas oito demos. O servidor só escuta na própria máquina.

As oito gravações novas de 20/12/2026 somam 23.399 estados, 910 eventos, 223.150 leituras individuais e 4.373 estados de inventário. A [extração em lote](Replay/README.md) lê os arquivos do Steam no local. O botão **Atualizar** recarrega os relatórios disponíveis em `artifacts/matches`. Ele não inicia a extração.

**Participante em comum** abre a tabela de resultados. A seleção automática é uma inferência a partir de uma única conta presente nas oito demos, conferida na buzina e 900 ticks depois. Os relatórios não incluem os identificadores de conta. Para abrir o gráfico dos times sem seguir um herói, selecione **Equipes**. O sufixo `~0` no link preserva essa escolha. O nome Bex indica a classe registrada para o ID 150, sem nome comercial no catálogo local.

O corte da reprodução usa a primeira fase de pós-jogo. **Incluir pós-jogo** permite inspecionar até o último tick, inclusive as alterações de patrimônio depois do fim da partida. As marcas amarelas no gráfico individual registram mudanças de itens. Os exemplos de dados e os critérios de leitura estão em [HUD da demo](Replay/HUD.md).

## Vídeos do perfil

O painel lateral **Leituras · HelenUI** usa o componente `renderEvidenceGallery` do projeto local Heldota, compilado de `src/Heldota.Viewer/web/src/calibration-evidence.ts`. O [compilador](Compare/build-panel.cjs) usa o TypeScript já instalado em Heldota. Para atualizar a cópia gerada, execute `node .\Compare\build-panel.cjs` no bloco protegido do exemplo abaixo. O comparador de Doom 3 usa o mesmo módulo. O cabeçalho em `artifacts/calibration-evidence.js` registra o SHA-256 do código de origem.

O painel usa os pixels do quadro pausado sem as máscaras sobrepostas. **Ir ao quadro** busca a amostra do perfil mais próxima. Selecione o perfil original ou ajustado, pesquise um valor e clique no recorte para destacar a região no vídeo. Durante a reprodução, a galeria mantém a última amostra pausada identificada pelo número do quadro.

Em **Replays**, os dados individuais e os totais por equipe usam o tick de atributos indicado. A vida e a mana totais somam os valores atuais. Um dado ausente em qualquer um dos cinco heróis impede a soma daquela coluna. As contagens de abates individuais não substituem o placar oficial.

Abra [Jogador](http://127.0.0.1:8797/#player) ou [Espectador](http://127.0.0.1:8797/#spectator). Se o servidor estiver parado, execute `Comparar.ps1`. Ele escuta em 127.0.0.1 e serve somente os arquivos autorizados em [server.cjs](Compare/server.cjs). A página compara duas leituras de um mesmo quadro. As abas pertencem a partidas diferentes.

O vídeo e o WebM de máscara têm 1.800 quadros a 60 Hz. **M** liga a camada, **Espaço** pausa e as setas movem um quadro. Clique numa amostra para ver **Áreas do HUD** naquele instante. O perfil roda nos quadros 0, 300, 600, 900, 1200, 1500 e 1799. A tabela mostra a amostra mais próxima. As caixas do perfil ajustado aparecem só no quadro analisado.

## Fontes e limites

- O Heldota local em `C:\dev\heldota` e o do servidor em `~/dev/heldota` estão no commit `f0467f8`. O perfil de partida é `C:\dev\helenui\dota2.json`, esquema 7, com 44 campos densos. A [auditoria](Calibration/README.md) associa cada calibração antiga ao respectivo vídeo por SHA-256.
- O trecho de jogador vem de `VIyX4bA70jQ` a partir de 01:55:00. A referência antiga em 01:54:59,983 indicava 10:27 de partida e placar 5 × 3. O trecho de espectador vem de `h9lxNsP56Gc` a partir de 00:15:00. Os recortes são locais, silenciosos e têm tarjas nas regiões das câmeras pessoais dessas transmissões.
- O replay `9059855376.dem` é de BetBoom contra Team Spirit conforme o registro `fixtures/README.md` do Heldota. Nenhum registro confirma alinhamento com esses vídeos. Não há comparação de movimentação, simulação nem render da Helengine nesta página.
- A leitura usa `RecognitionCliApplication.RunAsync`, `ProjectLoader.Load` e `RecognitionPipeline.AnalyzeAsync` do HelenUI. [check-layout.ps1](check-layout.ps1) testa uma cópia do perfil. Ela retira K/D/A e LH/DN isolados dos indicadores de espectador e preserva LVL LH/DN. No Windows, `artifacts/bench/dota2-adjusted.json` aponta para os glifos e modelos de referência da instalação do HelenUI. O perfil de origem permanece intacto.
- Em sete amostras, modo e placar do jogador foram de 4 para 6 leituras. No espectador permaneceram em 6. O relógio do jogador passou de 3 para 7 leituras e o do espectador permaneceu em 7. O [leitor adicional](Clock/add-reader.ps1) cobre o relógio menor do jogador. Clique nas detecções de **Equipes** ou **Inventário** para localizar a região no vídeo e conferir a confiança disponível.
- O [teste do relógio](Clock/check.ps1) salva `clock.json` com uma leitura a cada segundo e outra no último quadro. Houve 31 leituras em cada trecho, de 10:27 a 10:57 e de 14:33 a 15:03. Fora dos trechos, os resultados coincidiram com as 34 leituras antigas do jogador e as 28 do espectador selecionadas entre registros legíveis. Essa concordância com a calibração anterior não mede precisão contra o jogo.
- A [linha do tempo do replay](http://127.0.0.1:8797/#replay@24932) permite inspecionar a primeira eliminação, os heróis e os objetivos da partida separada. Veja [como extrair os eventos](Replay/README.md).
- O SAM 3 local testa [oito conceitos](concepts.json) a 3 Hz mais o último quadro. Há 91 amostras por vídeo. As classes são experimentais. As máscaras podem incluir partes da interface e não identificam um herói específico. O modo independente desativa o cálculo de IoU entre as gravações. Cada WebM VP9 de 960 × 540 é validado pelo MaskVideo a partir dos polígonos. Os arquivos gerados e os hashes ficam em `artifacts/bench`.

## Reprodução no Windows

Use uma reserva do Sweet Storage em `$w`. São necessários os binários locais do HelenUI, o catálogo configurado em `plugins/recognition-video/recognition-config.json`, Tesseract, FFmpeg com libvpx, .NET 10, Node, o ambiente Python com CUDA e os pesos locais de SAM 3. O encoder compartilhado é `..\doom3-harness\artifacts\MaskVideo\MaskVideo.exe`.

~~~powershell
.\Calibration\audit.ps1 -WorkDir $w
.\collect.ps1 -WorkDir $w -View player
.\collect.ps1 -WorkDir $w -View spectator
# Use em $a e $b as pastas impressas pelos dois comandos anteriores.
.\check-layout.ps1 -WorkDir $w -Runs @($a,$b)
.\layers.ps1 -WorkDir $w -Player $a -Spectator $b
# Use em $layers a pasta impressa por layers.ps1.
.\publish.ps1 -WorkDir $w -Player $a -Spectator $b -Layers $layers
.\Clock\check.ps1 -WorkDir $w
.\Replay\export.ps1 -WorkDir $w
.\Replay\export.ps1 -WorkDir $w -Hud
.\Alignment\check.ps1 -WorkDir $w
.\Comparar.ps1
$env:TEMP=$env:TMP=$w
& ..\Invoke-QuietTask.ps1 {
    node .\Compare\build-panel.cjs
    if ($LASTEXITCODE) { throw 'Falha ao preparar os recortes da HelenUI' }
    node .\Compare\test.cjs
    if ($LASTEXITCODE) { throw 'Falha no teste do comparador' }
}
~~~

Se os hashes das mídias mudarem, use outra pasta em `-OutputDir` para revisar o novo lote antes da troca. O servidor usa `artifacts/bench`.

O painel **Conferir com a demo de referência** confronta o placar lido no vídeo com as amostras da partida 9059855376 no mesmo segundo inteiro, antes do pós-jogo. O relatório [Alignment](Alignment/Program.cs) distingue leitura ausente, segundo sem amostra, placar diferente e casos com múltiplos placares possíveis. No jogador, seis divergiram e um ficou sem leitura. No espectador, três coincidiram, três divergiram e um ficou sem leitura. Nem as coincidências nem os IDs reconhecidos pelo perfil provam correspondência entre gravações.

Para testar a biblioteca local inteira, execute `node .\Compare\test.cjs --matches` no mesmo bloco protegido do teste normal. O teste confere as oito partidas pessoais deste lote e a referência. Entre a buzina de cada partida e o início do pós-jogo, o participante recorrente tem posição e atributos em 20.422 de 20.422 amostras. A verificação considera os instantes exportados, não cada tick da simulação. As abas de vídeo aceitam links por quadro e filtros, como [Personagem e Vida no Q 600](http://127.0.0.1:8797/#spectator@600?layers=01).
