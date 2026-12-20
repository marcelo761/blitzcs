# Typed Interoperability & Semantic Compatibility

Tipos são preservados nos identificadores, AST, IR, ponte `BB` e chamadas C#.
As duas linguagens geram um único assembly Roslyn, sem reflexão ou resolução
de overloads por chamada durante a execução.

| BASIC | .NET / C# | Inicialização |
|---|---|---|
| Integer `%` | `System.Int32` / `int` | `0` |
| Float `#` | `System.Single` / `float` | `0.0` |
| String `$` | `System.String` / `string` | `""` |

Declarações sem sufixo são inteiras. Referências sem sufixo usam o tipo declarado;
sufixos explícitos incompatíveis geram diagnóstico. Um sufixo na chamada BASIC
verifica o retorno, sem convertê-lo. Funções sem `Return` retornam o valor inicial
do seu tipo. Locais, parâmetros e globais preservam seus escopos anteriores.

## Conversões e operações

As regras foram verificadas no código original, conforme
[typed-semantics-research.md](typed-semantics-research.md). Não são evidência de
equivalência diferencial executável.

- Atribuições, argumentos e retornos BASIC permitem conversão entre os três
  primitivos. `Int`, `Float` e `Str` usam os mesmos helpers de compatibilidade.
  Casts aceitam um operando unário com ou sem parênteses, incluindo os sufixos
  opcionais correspondentes: `Int 3.5`, `Int%(3.5)`.
- Integer com Integer mantém aritmética inteira; Integer com Float promove para
  Single. `+` com String formata os operandos e concatena; outros operadores
  aritméticos com String são erros.
- Divisão inteira trunca rumo a zero. Float→Integer usa o inteiro mais próximo,
  com empates para par: `Int(2.5)=2`, `Int(3.5)=4`. Um cast C# truncante não
  implementaria essa política observada no caminho de constantes original.
- Parsing reconhece prefixos decimais com sinal/espaços. `Int(" -42tail")=-42`,
  `Int("1e2")=1`; ausência de prefixo produz zero. Float aceita ponto e expoente.
- Float é formatado com seis dígitos significativos e `.0` para valores inteiros;
  expoentes são usados fora da faixa fixa. Parsing/formatação são invariantes à
  cultura .NET corrente. Não se usa `ToString()` cultural como tradução legada.
- String lida pelo BASIC normaliza `null` fornecido por C# para vazia.

## Ponte e resolução estática

`Global fraction#=1.5` produz `BB.fraction` de tipo `float`; `Global message$`
produz `BB.message` de tipo `string`. Funções preservam parâmetros e retornos:
`Function Scale#(v#,factor#)` exporta `BB.scale(float,float)` retornando `float`.
Globais usam os mesmos campos estáticos, sem serialização nem cópia de estado.
C# usa nomes normalizados para minúsculas, com escape `@` quando necessário.

Chamadas de C# para `BB` seguem a tipagem C#: a conversão histórica acontece em
atribuições, parâmetros e retornos controlados pelo compilador BASIC. Não se
reescrevem as operações do próprio código C# embutido.

`CS::Namespace.Type.Method(...)` resolve símbolos em uma compilação de análise
com os módulos C# e assinaturas tipadas de `BB`. Os módulos não são executados.
Usa-se o modelo semântico [GetSymbolInfo](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.csharp.csharpextensions.getsymbolinfo?view=roslyn-dotnet-5.0.0)
e o grupo de métodos Roslyn. Na emissão final, são chamadas diretas.

Só participam assinaturas acessíveis, estáticas, não genéricas, de aridade fixa,
com parâmetros Integer/Float/String. Correspondência exata é preferida;
Integer→Float é a única promoção implícita em `CS::`. Outras conversões exigem
`Int`, `Float` ou `Str` antes da chamada. As conversões escolhidas são emitidas
explicitamente, evitando nova seleção de uma assinatura diferente pelo C#.
Alternativas sem uma melhor opção geram diagnóstico de ambiguidade.

Retornos são Integer/Float/String. O alargamento seguro de `byte`, `sbyte`,
`short`, `ushort` e `char` para Integer permanece disponível da ponte anterior.
Assinaturas .NET não suportadas não ocultam alternativas primitivas válidas.
Métodos ausentes, tipos inválidos e ambiguidades apontam para o `.bb`;
erros nos corpos C# usam `#line` na compilação final.

Campos estáticos, constantes (`const`) e propriedades estáticas acessíveis em
`<?cs module ?>` também podem ser lidos como `CS::Namespace.Type.Member` (sem
parênteses) e gravados como `CS::Namespace.Type.Member = valor`. Aplicam-se as
mesmas regras de tipagem da ponte (`int`, `float`, `string` com normalização
`null`→`""` na leitura, `BB.Types.*`, promoção Integer→Float e alargamento seguro
de `byte`/`sbyte`/`short`/`ushort`/`char` na leitura). Membros de instância,
`const`/`readonly`/`init` na escrita e propriedades sem getter/setter acessível
geram diagnóstico em tempo de compilação.

## Objetos e arrays

Cada `Type` BASIC é a classe `BB.Types.<nome>` (nome em minúsculas), a mesma
instância usada pelo programa BASIC: não há cópia nem serialização. Os campos são
membros `@<campo>`. A classe tem os membros estáticos da lista do tipo:

| C# | BASIC |
|---|---|
| `New()` | `New T` |
| `First()`, `Last()` | `First T`, `Last T` |
| `After(x)`, `Before(x)` | `After x`, `Before x` |
| `Delete(x)`, `DeleteEach()` | `Delete x`, `Delete Each T` |
| `Each()` | `For x.T = Each T` |
| `Handle(x)`, `Object(h)` | `Handle(x)`, `Object.T(h)` |

`CS::` aceita argumentos de um `Type` quando o parâmetro C# é a classe
correspondente (sem conversão entre tipos diferentes), aceita `Null` para qualquer
classe de `Type` e aceita retornos dessas classes. Um método `void` pode ser
chamado como instrução; usá-lo como valor é erro de compilação. Objetos apagados
seguem as regras do BASIC: `After`/`Before` exigem um objeto vivo.

Cada array `Dim` é `BB.Arrays.<nome>`, com o indexador `[i]`, `[i, j]` ou
`[i, j, k, ...]` (por referência, de leitura e escrita), `Rank` e `Length(eixo)`
(limite superior + 1). Os limites são verificados como no BASIC e o erro informa
`C#` como local. Arrays Blitz (`Local a[10]`, `Field a[10]`) não atravessam o
`CS::`, como no original, que também não os aceita como parâmetro.

```blitzbasic
Type Player
  Field name$
  Field score%
End Type
<?cs module
public static class Game
{
    public static BB.Types.player Spawn(string name, int score)
    {
        var player = BB.Types.player.New();
        player.@name = name;
        player.@score = score;
        return player;
    }
    public static int Total() { var sum = 0; foreach (var p in BB.Types.player.Each()) sum += p.@score; return sum; }
}
?>
a.Player = CS::Game.Spawn("Ana", 40)
Print CS::Game.Total()
```

Os testes estão em `tests/BlitzCS.Compiler.Tests/HybridObjectArrayTests.cs`.

## Demonstração

```bash
dotnet run --project src/BlitzCS.CLI -- build samples/Hybrid/typed.bb -o artifacts/typed.dll
dotnet artifacts/typed.dll
```

O exemplo troca os três tipos nos dois sentidos e altera as três globais em C#:

```text
42
3.5
[Blitz] C#
```

## Limites conhecidos

- Sem comparação executável com o original. Precisão intermediária/arredondamento
  x87 pode diferir da política Single/empates-para-par testada localmente.
- Float→Integer não finito/fora de faixa usa `int.MinValue`; overflow de prefixo
  inteiro usa módulo 32 bits. Essas políticas não são equivalência universal com
  C/MSVC em casos indefinidos ou dependentes do ambiente.
- Expoentes usam `e±ddd`. Formatação de fronteira, denormais, NaN, infinitos,
  locale C e encoding de `BBStr` precisam de validação diferencial. Strings .NET
  são UTF-16; não há garantia de equivalência de bytes com strings legadas.
- O folding dos primitivos suportados agora reconhece conversões literais:
  `4 / Int("none")` produz diagnóstico de divisão por zero na compilação. Isso
  corrige a limitação registrada na primeira entrega tipada; fronteiras x87/CRT
  ainda aguardam comparação executável.
- Não há `ref`, `out`, `params`, genéricos, opcionais, retorno `double` ou
  importação configurável de assemblies externos em `CS::`.
- Estruturas de controle e arrays primitivos são tratados no contrato de
  [linguagem legada](legacy-language.md). API completa de strings, renderização e
  shutdown legado completo continuam fora do subconjunto.

Próximo passo: executar fixtures no compilador/runtime original e comparar casts,
formatação, fronteiras numéricas e diagnóstico de constantes.


## Evidência diferencial posterior

O milestone de objetos passou a executar a distribuição oficial Blitz3D V1.118
via Proton; consulte `original-adapter.md` e `validation.md`. A fixture de
formatação revelou que o original preserva o ponto em `1.e-004`; runtime e
folding de constantes foram corrigidos com esse dado. Esse resultado limitado
não resolve todas as fronteiras x87/CRT, valores não finitos ou encoding.
