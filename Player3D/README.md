# Replays 3D na Helengine para Windows

Selecione [a partida local](../README.md#replays-na-helengine). Na gravação usada no teste, a buzina fica no tick 6024 e o primeiro abate no tick 7474. Para abrir o painel, execute `C:\dev\helprojs\dota2-harness\Comparar.ps1 -Replay3D`.

- **Helengine 3D** usa o mapa do Heldota, marca os jogadores por time e realça o selecionado em amarelo. Os números no mapa inteiro seguem as linhas da tabela. O seletor de partida mantém o modo 3D.
- **▶** toca em 1× por padrão no modo 3D. Clique em um evento, arraste a barra ou use as setas. Espaço pausa e retoma quando o foco está fora de um controle. **⛶** amplia a câmera. Esc retorna ao painel.
- **Seguir herói** usa uma das três configurações abaixo. O nome de cada configuração descreve o enquadramento. O centro acompanha a posição do herói. A trajetória original do mouse e da câmera pessoal segue sem validação.
- **Atualização do painel 3D** limita os pedidos do navegador ao renderizador local. O padrão é 30 Hz. Há opções de 15, 10 e 5 Hz. Em **Só na pausa**, os dados da partida avançam durante a reprodução e a imagem DX9 é solicitada ao pausar ou escolher um instante com o replay parado. O seletor preserva a velocidade da partida. Uma requisição cancelada pelo navegador pode já ter entrado no renderizador.

O teste de fila em [test-frame-budget.cjs](../Compare/test-frame-budget.cjs) usa relógio virtual e respostas simuladas. Ele não carrega a partida, abre o navegador ou inicia o DX9. O limite é de solicitações por segundo. O FPS obtido depende do renderizador e do navegador.

| Vista | Distância Source | Inclinação | FOV base |
|---|---:|---:|---:|
| Padrão | 1200 | 60° | 70° |
| Equipe | 2600 | 60° | 55° |
| Perto | 1134 | 38° | 45° |

As configurações vêm da [conferência de 13 funções pelo Ghidra](CAMERA-CPP.md). A projeção quadrada aplica o FOV base diretamente como ângulo vertical. A conversão final do cliente ainda precisa de comparação visual. A [análise da demo e do Heldota](REFERENCIAS-CPP.md) separa o que foi medido das hipóteses.

## Dados e limites

O servidor local inicia um processo C# persistente sob demanda. O renderer usa o Core, Direct3D 9, MapCameraComponent e MapCoordinates. O mapa em `artifacts/heldota/maps` veio do projeto privado `~/dev/heldota/player/assets/maps`. Os lotes importados preservam 9.401.228 vértices e 10.998.902 triângulos. A união por material reduz 21.940 intervalos para 1.125 antes do descarte por câmera. O mapa tem diffuse aproximada, tons de terreno para distinguir os lados, água translúcida sem diffuse, uma luz e transparência por máscara. Há limitações visíveis nas árvores e no terreno. Os marcadores são geometria da Helengine. As legendas e barras de vida são desenhadas após a leitura do buffer DX9. Modelos e animações de heróis, tropas e efeitos de habilidades ficam fora desta visualização.

O [exportador](../Replay/README.md) gera `replay.json`, `replay-hud.json` e, na extração em lote, `replay-z.json`. A altura é unida pela partida, SHA-256, tick e herói. **XYZ** indica altura gravada para todos os marcadores. **XY** indica uso de terreno estimado para pelo menos um, inclusive na demo de referência. A posição de alguém morto pode ser a última registrada. As oito gravações pessoais têm 223.150 posições com três eixos. O painel conserva os valores da amostra anterior e o 3D suaviza deslocamentos curtos entre amostras de até um segundo. Saltos grandes e mudanças de vida ou morte usam o instante registrado.

O endereço aceita apenas a máquina local. Uma fila limitada entrega um JPEG de 800 × 800 por pedido, com um pedido por vez no navegador e limite de 30 por segundo. O processo encerra após dois minutos ocioso. FPS RENDER mede atualização, desenho e leitura do buffer. O FPS visto no navegador também depende da composição, codificação, entrega e apresentação.

## Compilação e teste

Use PowerShell a partir de `C:\dev\helprojs\dota2-harness`, com a pasta absoluta de uma reserva Sweet Storage válida em `$w`. A compilação usa .NET 9, as DLLs do checkpoint DX9 do projeto e o checkout local de Heldota. O comparador precisa estar em execução para os testes.

~~~powershell
.\Player3D\build.ps1 -WorkDir $w
$env:TEMP=$env:TMP=$w
& ..\Invoke-QuietTask.ps1 {
    node .\Compare\test.cjs --dx9 --play30
    if ($LASTEXITCODE) { throw 'Falha no teste DX9' }
}
~~~

No teste de 20/12/2026, Chrome em janela oculta e RTX 4090, o painel exibiu 874 quadros em 30,2 segundos de partida, do tick 6024 ao 6930. A taxa medida entre o primeiro e o último quadro desenhado foi 28,92 FPS. O Chrome de teste usou a ampliação dentro da janela. Os testes verificaram seleção, seek, pausa, alternância 2D/3D, câmera, ampliação e rejeição de rotas inválidas. As provas locais ficam em `artifacts/replay3d-review`.
