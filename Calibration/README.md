# Auditoria das calibrações do Heldota

Com o SDK .NET 10 e uma reserva do Sweet Storage em `$w`, execute a partir de `dota2-harness`.

~~~powershell
.\Calibration\audit.ps1 -WorkDir $w -HeldotaRoot C:\dev\heldota
~~~

A opção `-TestOnly` usa registros sintéticos e dispensa os vídeos. A execução normal publica `artifacts/calibration.json` depois dos testes e da leitura completa. O programa só lê as calibrações e os vídeos locais. A saída contém os IDs, nomes de arquivo verificados, contagens por sinal e leituras numéricas de relógio e placar. Nenhum quadro, texto OCR ou caminho absoluto das gravações é exportado.

## Interpretação

- `verifiedVideos` lista os arquivos cujo conteúdo confere com o SHA-256 da análise. Uma lista vazia indica que a mídia exata não foi encontrada em `data/videos`.
- `observations` conta as amostras gravadas. A cobertura de cada sinal é `observed / observations`. O campo `missing` conta amostras onde o sinal não consta no registro. Leituras presentes, mas inválidas ou ambíguas, ficam discriminadas em `statuses`. A cobertura não mede a precisão do OCR.
- `clockReadings` preserva o instante do vídeo em segundos e o valor numérico de `game.clock`, inclusive zero. O placar usa as chaves `player.*.score` no modo jogador e `*.score` no espectador. O relatório não interpola leituras nem supõe que um vídeo contenha uma única partida.
- `confirmedMatchIds` exige uma descoberta explicitamente confirmada no arquivo. `candidateFixtureIds` restringe esses IDs aos nomes numéricos de arquivos `.dem` com cabeçalho PBDEMS2. Esses nomes são indícios locais, sem validação do identificador interno da demo. `alignedRecords` conta registros com intervalo de ticks, incluindo possíveis revisões.
- `truncated` indica uma cauda incompleta. Os dados lidos até o último registro íntegro continuam disponíveis. Uma falha na integridade de um registro interrompe a publicação.

## Fontes consultadas

No Heldota, o projeto referencia `src/Heldota.Calibration`. A identidade vem de `Jobs/CalibrationRunner.RunAsync`. O leitor usa `CalibrationStore.InspectCommitted` e `HelenUiObservationReader.Parse`. Os sinais de confronto são os usados por `Discovery/DotaMatchEvidence.FromObservations`. A confirmação de vínculo segue os registros emitidos por `Jobs/DotaCalibrationCorrelator.PollAsync`, após `Discovery/MatchCandidateResolver.Resolve`. Esta auditoria não infere comportamento interno do jogo a partir dos vídeos.
