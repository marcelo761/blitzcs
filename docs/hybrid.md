# Interoperabilidade híbrida inicial

Contrato desta entrega: um `.bb` pode conter BASIC e blocos C# compilados
uma única vez, no mesmo assembly .NET. Não há intérprete C# nem reflexão por
chamada. O programa continua usando o host de console desta fase.

## Estado e chamadas

```text
Global answer%=0

<?cs module
public static class MathBridge
{
    public static int Compute() => BB.add(19, 22);
}
?>

answer = CS::MathBridge.Compute()
<?cs
BB.answer += 1;
?>
Print answer
End

Function Add%(left%, right%)
    Return left + right
End Function
```

A saída deve ser `42`: BASIC chama `MathBridge.Compute`, C# chama a função BASIC
`add`, o resultado retorna a BASIC, um bloco C# modifica a global e BASIC lê o
mesmo estado. O exemplo completo fica em `samples/Hybrid/answer.bb`.

`BB` é a ponte gerada: globais são campos estáticos tipados e funções são métodos
estáticos com parâmetros e retorno `int`, `float` ou `string`. C# usa os nomes BASIC normalizados para
minúsculas, sem `%`, `#` ou `$`; nomes que sejam palavras reservadas C# usam `@`, como
`BB.@class`. BASIC permanece case-insensitive; C# mantém suas regras de case.
Não há cópia de estado entre as linguagens.

`<?cs ... ?>` contém instruções executáveis no ponto do programa e declarações
no nível da unidade de compilação, podendo combinar ambos no mesmo bloco. A
abertura antiga `<?cs module` é aceita como equivalente a `<?cs`. Use classes
ou namespaces com chaves para agrupar definições. A ponte `BB` e a classe de
entrada do programa são nomes reservados à geração.

`CS::Namespace.Type.Method(...)` resolve métodos estáticos via Roslyn, com
argumentos primitivos BASIC, instâncias `BB.Types.*`, `Null` ou referências
C#, incluindo parâmetros opcionais/default finais e sobrecargas. Retornos
`int`, `float`, `string`, `void` (somente como instrução), `BB.Types.*`,
referências C# e alargamento seguro de `byte`/`sbyte`/`short`/`ushort`/`char`
são suportados. `double`, `bool`, `long`, `object` e conversões estreitas
implícitas geram diagnóstico (`BCS1008`/`BCS1009`/`BCS1015`/`BCS1017`). Métodos
e overloads C# continuam case-sensitive. Esta extensão é um contrato do
BlitzCS, não sintaxe histórica do BlitzBasic.

## Escopos e tipos

- `Global` declara estado compartilhado no programa principal. Sua inicialização
  acontece na posição da declaração; valores iniciais são zero numérico ou String vazia.
- `Local` e variáveis implícitas pertencem ao programa principal ou à função que
  as contém. Funções não capturam locais do programa principal. Em blocos `<?cs ?>`
  embutidos, `BB.nome` (e `BB::Funcao.nome`) acessa diretamente a própria variável
  local ou parâmetro em escopo, inclusive por `ref`.
- Parâmetros são passados por valor. Locais podem sombrear globais; não são
  exportados pela ponte `BB`.
- O inicializador é resolvido antes da nova declaração: em uma função,
  `Local total%=total` lê uma global `total` já visível antes de sombreá-la.
- Funções são resolvidas antes das instruções, permitindo chamadas a definições
  posteriores. Funções Integer, Float e String são suportadas.
- Atribuições C# aos campos tipados são verificadas por Roslyn; não há `dynamic`,
  dicionário de objetos ou conversão textual usados pela ponte.

Variáveis `$`, valores `#`, conversões primitivas, instâncias C# (`CS::New`,
`CS::(...)`, `CS::Cast`), objetos BASIC (`BB.Types.<nome>`) e arrays `Dim`
(`BB.Arrays.<nome>`) estão detalhados no [contrato tipado](typed-interop.md).
Globais e funções não podem compartilhar o mesmo nome na ponte (`BCS1030`).
Parâmetros opcionais/default são suportados em funções BASIC, declarações
externas (`--externals`), construtores, métodos de instância e chamadas
estáticas `CS::`. Arrays Blitz (vetores fixos) não atravessam `CS::` (`BCS1003`),
como no Blitz3D original; passe seus elementos. Os tipos C# disponíveis vêm das
referências do host e dos catálogos externos (`--externals`).
Funções sem `Return` retornam o valor inicial do tipo. `End` dentro de uma função termina o processo
com código zero (ou desenrola via exceção no modo hospedado).

## Delimitadores e diagnósticos

O fechamento `?>` só termina um bloco fora de literais e comentários C#.
Literais comuns, verbatim, interpolados e raw precisam preservar seu conteúdo.
O lexer não deve interpretar marcadores dentro de strings ou comentários BASIC.

Erros BASIC e de interoperabilidade indicam o `.bb`, linha, coluna e código
estável (`BCS10xx`) quando aplicável; erros C# usam mapeamentos `#line` para
o mesmo arquivo e linha. Blocos incompletos são erros, sem geração parcial do
assembly. C# embutido é código do próprio programa, com as permissões normais
desse programa; não há sandbox de execução.

## Critérios de aceitação

Testes de componentes devem cobrir escopos, resolução de funções, declarações
inválidas e captura de blocos. Integração deve executar o exemplo `42`, verificar
estado compartilhado nos dois sentidos e rejeitar tipos incompatíveis com
diagnósticos no `.bb`. Todos os testes e o exemplo legado devem continuar passando.
Compatibilidade diferencial com o Blitz3D original não é alegada.

## Evidência da primeira entrega inteira

`scripts/verify.sh` passou em Release com 84 testes (49 do compilador e 35 de
emissão/CLI), sem avisos ou erros de build. O exemplo híbrido gerou
`artifacts/answer.dll` e imprimiu `42`; o exemplo legado preservou sua saída.

A ampliação atual é descrita em [typed-interop.md](typed-interop.md); os critérios
e medições de maturidade no Windows ficam em [maturity/interop.md](maturity/interop.md).
