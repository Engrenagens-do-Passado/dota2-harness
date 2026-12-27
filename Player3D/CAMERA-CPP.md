# Câmera do visualizador de replays

A câmera comum do cliente local inicia o zoom em **0,5**. Com os valores de fábrica e sem substituições, isso dá **1.200 unidades de distância**, **60° de inclinação** e **70° de FOV base**. São valores de referência para a visão geral. Um replay pode trazer outro enquadramento, especialmente nos modos de espectador.

## Evidência local

Análise estática do C++ compilado de `F:\steam\steamapps\common\dota 2 beta\game\dota\bin\win64\client.dll` em Windows x64. Arquivo de 121.177.240 bytes com SHA-256 `c0e7c521f3f0b592a2df297b3992e090a56421da6f8773a76fa4203d3fcc7b68`. Foram usados leitura local do PE e GNU objdump em trechos referentes à câmera. O jogo permaneceu fora desta verificação. As classes e os nomes privados das funções não foram recuperados. As referências abaixo são RVAs da imagem compilada, base preferencial `0x180000000`, e posições em bytes no arquivo dessa versão.

Também conferi o pseudocódigo no **Ghidra 12.2** local. Usei o modo headless para x86-64 Windows, com `-noanalysis`, em um projeto temporário. Selecionei apenas as nove funções de registro, a rotina de reinicialização, a atualização da câmera e as duas funções matemáticas da curva. O decompilador concluiu as 13 funções. O teste foi estático, com as referências de dados resolvidas pelo arquivo local. O projeto temporário foi descartado.

Os nove registros de variáveis passam o nome e uma constante de ponto flutuante à mesma rotina no RVA `0x5CC670`. O pseudocódigo confirmou que a terceira entrada de cada chamada corresponde ao float da linha respectiva. A tabela identifica o ponto de referência ao nome e a posição do valor inicial, ambos em hexadecimal.

| Variável | Padrão | RVA da referência ao nome | Posição do float no arquivo |
| --- | ---: | ---: | ---: |
| dota_camera_distance_min | 1134 | 3E09F2 | 53974DC |
| dota_camera_distance | 1200 | 3E0942 | 492D5A8 |
| dota_camera_distance_teamspec | 2600 | 3E0A92 | 53974E4 |
| dota_camera_pitch_min | 38 | 3E2312 | 528C874 |
| dota_camera_pitch_max | 60 | 3E21D2 | 4276CF0 |
| dota_camera_pitch_max_teamspec | 60 | 3E2272 | 4276CF0 |
| dota_camera_fov_min | 45 | 3E1592 | 423E084 |
| dota_camera_fov_max | 70 | 3E14E2 | 428D724 |
| dota_camera_fov_min_teamspec | 55 | 3E1632 | 53974CC |

O inicializador no RVA `0x20A0C70` define zoom atual e alvo em 0,5. A rotina em `0x20C8AB0` volta a escrever 0,5 e FOV 70 antes de chamar a atualização. A função `0x20F1220` decide a projeção base entre os planos de zoom. Ela consulta o par distância e campo de visão em `0x20C42A0` e `0x20C5E20`. Os limites de inclinação em `0x20C5EF0` e `0x20C5F10` aceitam substituições positivas. A tabela local de configurações também admite a combinação 1134 e 67° em vez de 1200 e 70° quando a opção correspondente está ativa.

## Interpolação observada

Para um zoom normalizado `z`, a distância e a inclinação usam interpolação linear limitada. O FOV aplica antes a curva `z² × (3 − 2z)`, calculada em `0x717A30`, seguida do remapeamento limitado em `0x5F4C10`. O Ghidra confirmou essa ordem de operações nos dois ramos da atualização e as duas constantes da reinicialização. O segmento normal usa a faixa 0 a 0,5. O ramo de espectador `teamspec` estende o zoom de 0,5 a 1. Os valores abaixo resultam dos padrões da tabela.

| Zoom | Distância | Inclinação | FOV base |
| ---: | ---: | ---: | ---: |
| 0 | 1134 | 38° | 45° |
| 0,25 | 1167 | 49° | 52,8125° |
| 0,5 | 1200 | 60° | 70° |
| 0,75 com teamspec | 1900 | 60° | 59,6875° |
| 1 com teamspec | 2600 | 60° | 55° |

## Conferir os valores da instalação

O bloco PowerShell lê só os valores listados e recusa outra revisão. Para conferir os vínculos com as variáveis na mesma compilação, abra a função de registro que contém cada RVA indicado na tabela e confira o argumento float imediatamente anterior à referência do nome.

~~~powershell
$file = 'F:\steam\steamapps\common\dota 2 beta\game\dota\bin\win64\client.dll'
$hash = 'c0e7c521f3f0b592a2df297b3992e090a56421da6f8773a76fa4203d3fcc7b68'
if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $hash) {
    throw 'Outra versão do cliente. Revalide as constantes de câmera.'
}
$reader = [IO.BinaryReader]::new([IO.File]::OpenRead($file))
try {
    foreach ($pos in 0x53974DC,0x492D5A8,0x53974E4,0x528C874,0x4276CF0,0x4276CF0,0x423E084,0x428D724,0x53974CC) {
        $reader.BaseStream.Position = $pos
        $reader.ReadSingle()
    }
} finally {
    $reader.Dispose()
}
~~~

O FOV registrado é anterior à conversão final de projeção. A leitura não comprova qual eixo e proporção de tela a câmera usa nessa conversão. Tratar 70° como horizontal em 4:3 e convertê-lo para vertical seria uma hipótese que precisa de comparação com um quadro do cliente. Também faltam validação do modo gravado em cada replay, deslocamentos por terreno e substituições de câmera dirigidas pelo observador.
