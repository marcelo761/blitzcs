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

## Blocos C# embutidos

Use `<?cs ... ?>` para executar C# no ponto do programa BASIC e para declarar
tipos e namespaces. Cada bloco pode combinar os dois.

```blitzbasic
<?cs
Console.WriteLine(Mensagens.Ola());
public static class Mensagens
{
    public static string Ola() => "Hello World";
}
?>
Print CS::Mensagens.Ola()
```

O Roslyn classifica as instruções executáveis e as declarações. As instruções
seguem o fluxo do BASIC, inclusive dentro de funções e laços. Declarações de
tipos, namespaces e diretivas `using` aparecem em blocos no nível principal.
`System` está disponível por padrão. A abertura antiga `<?cs module` é
aceita como equivalente a `<?cs`.

## Ponte e resolução estática

`Global fraction#=1.5` produz `BB.fraction` de tipo `float`; `Global message$`
produz `BB.message` de tipo `string`. Funções preservam parâmetros e retornos:
`Function Scale#(v#,factor#)` exporta `BB.scale(float,float)` retornando `float`.
Globais usam os mesmos campos estáticos, sem serialização nem cópia de estado.
C# usa nomes normalizados para minúsculas, com escape `@` quando necessário.

Em instruções C# embutidas, `BB.nome` também acessa variáveis locais e
parâmetros BASIC já disponíveis naquele ponto. Ler, atribuir ou passar uma
variável por `ref` opera sobre a própria variável BASIC.

```blitzbasic
vida# = 40
<?cs
BB.vida -= 10;
Console.WriteLine($"Vida: {BB.vida}");
?>
Print vida
```

Dentro de uma função BASIC, a referência local tem precedência quando há uma
global com o mesmo nome. Nesse caso, `global::BB.nome` acessa a global.
Para indicar a local explicitamente, use `BB::Funcao.nome` num bloco C#
executado dentro dessa função BASIC. A forma qualificada também acessa os
parâmetros da chamada atual. Por exemplo:

```blitzbasic
Global vida% = 40
Print Atualizar(5)

Function Atualizar%(quanto%)
    Local vida% = 20
    <?cs
    BB::Atualizar.vida += BB::Atualizar.quanto;
    Console.WriteLine(global::BB.vida);
    ?>
    Return vida
End Function
```

Cada chamada, inclusive numa recursão, acessa suas próprias variáveis locais.
No programa principal, uma declaração `Local` e uma `Global` precisam ter nomes
diferentes. Métodos declarados em classes C# acessam globais por `BB` e recebem
valores locais como argumentos.

Chamadas de C# para `BB` seguem a tipagem C#: a conversão histórica acontece em
atribuições, parâmetros e retornos controlados pelo compilador BASIC. Não se
reescrevem as operações do próprio código C# embutido.

`CS::Namespace.Type.Method(...)` resolve símbolos em uma compilação de análise
com as declarações C# e as assinaturas tipadas de `BB`.
Usa-se o modelo semântico [GetSymbolInfo](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.csharp.csharpextensions.getsymbolinfo?view=roslyn-dotnet-5.0.0)
e o grupo de métodos Roslyn. Na emissão final, são chamadas diretas.

Só participam assinaturas acessíveis, estáticas, não genéricas, com parâmetros
Integer/Float/String ou referências compatíveis; parâmetros opcionais/default
finais são suportados e seguem preferência por melhor conversão de argumentos e,
no empate, menos parâmetros omitidos. Correspondência exata é preferida.
Integer→Float é a única promoção numérica implícita nesse formato. Use `Int`,
`Float` ou `Str` para outras conversões BASIC. A ponte emite explicitamente as
conversões escolhidas. Alternativas sem uma melhor opção geram diagnóstico de
ambiguidade (`BCS1007`).

Retornos podem ser `void` (somente como instrução; uso como valor gera `BCS1032`),
Integer, Float, String ou referências compatíveis.
O alargamento seguro de `byte`, `sbyte`,
`short`, `ushort` e `char` para Integer permanece disponível da ponte anterior.
Assinaturas .NET não suportadas não ocultam alternativas primitivas válidas.
Métodos ausentes, tipos inválidos e ambiguidades apontam para o `.bb` com código
estável `BCS10xx`; erros nos corpos C# usam `#line` na compilação final.

Campos estáticos, constantes (`const`) e propriedades estáticas acessíveis em
`<?cs ?>` também podem ser lidos como `CS::Namespace.Type.Member` (sem
parênteses), encadeados com campos, propriedades e métodos de instância
(`CS::T.Prop.Metodo()`, `CS::T.Campo.Prop`, `CS::T.Campo.Prop = valor`), e
gravados como `CS::Namespace.Type.Member = valor`. Aplicam-se as
mesmas regras de tipagem da ponte (`int`, `float`, `string` com normalização
`null`→`""` na leitura, `BB.Types.*`, promoção Integer→Float e alargamento seguro
de `byte`/`sbyte`/`short`/`ushort`/`char` na leitura). Escritas em
`const`, `readonly` ou `init` e acessos sem getter ou setter acessível
geram diagnóstico em tempo de compilação. Identificadores C# iniciados por `_`
(ex.: `CS::__BlitzObject`, `CS::__BlitzArray<int>`) são aceitos dentro de `CS::`,
enquanto identificadores BASIC continuam rejeitando `_` inicial.

## Instâncias C#

Use o sufixo `.CS::Tipo` para declarar uma referência em BASIC e
`CS::New Tipo(...)` para chamar um construtor. Com `CS::(expressão).Membro`,
você pode ler ou atribuir campos e propriedades e chamar métodos na instância.
Também é possível encadear membros depois de uma chamada, como em
`CS::Game.Fabrica.Criar().Agir()`. Nomes de tipos e membros C# diferenciam
maiúsculas de minúsculas.

```blitzbasic
<?cs
namespace Game
{
    public interface IAtor { string Agir(); }
    public abstract class Ator : IAtor
    {
        public string Nome { get; set; } = "";
        public abstract string Agir();
    }
    public sealed class Jogador(int energia) : Ator
    {
        public int Energia { get; } = energia;
        public override string Agir() => $"{Nome}: {Energia}";
    }
}
?>
Local ator.CS::Game.Ator = CS::New Game.Jogador(40)
Local acao.CS::Game.IAtor = ator
CS::(ator).Nome = "Ana"
Print CS::(acao).Agir()
Print CS::Cast(Game.Jogador, ator).Energia
```

A atribuição preserva a instância e aceita conversões implícitas de referência,
como classe derivada para base ou classe para interface. O despacho virtual
segue o CLR. `CS::Cast(Tipo, expressão)` aplica um cast de referência C#,
incluindo a verificação em execução. `Null` pode ser atribuído à referência.
A igualdade BASIC (`=`/`<>`) entre referências compatíveis — incluindo uma
instância de `Type` BASIC e uma referência C# compatível como
`CS::__BlitzObject` — compara identidade CLR (`ReferenceEquals`). Entre duas
referências de `Type` BASIC ou `Type` vs `Null`, objetos apagados continuam
tratados como `Null` (`__BlitzObject.Equal`).

Tipos anuláveis (`int?`, `string?`, `List<int?>`), tuplas sintáticas
(`(int, string)`), genéricos abertos (`List<>`), `ValueTuple<...>`,
`Nullable<T>`, `System.Object`, `bool`, `double` e `long` são rejeitados na
sintaxe de tipo `CS::` com diagnóstico explícito `BCS1001` e posição no `.bb`;
tipos fechados de referência como `System.Tuple<int, string>` e
`System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<int>>`
são aceitos.

Construtores e métodos de instância usam a resolução de sobrecarga do Roslyn,
incluindo inferência genérica, parâmetros opcionais e `params`. Tipos fechados
como `System.Collections.Generic.List<Game.Ator>` podem ser usados em
declarações e construções. Uma referência C# pode ser passada de BASIC para
C# e retornada ao BASIC.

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

Cada array `Dim` é `BB.Arrays.<nome>` (tipo público `__BlitzArray<T>` com
membros `internal`, permitindo assinaturas `public` em módulos C# assim como
`BB.Types`), com o indexador `[i]`, `[i, j]` ou
`[i, j, k, ...]` (por referência, de leitura e escrita; `params ReadOnlySpan<int>`
evita alocação em 3D+), `Rank` e `Length(eixo)` (limite superior + 1, com
validação de eixo). A compilação de análise (`BlitzBridgeProbe`) expõe as
formas reais de `BB.Types` e `BB.Arrays` (incluindo `Dim` dentro de blocos
condicionais no programa principal) para que módulos C# que os utilizem em
assinaturas ou corpos resolvam normalmente via `CS::`. Os limites são verificados como no BASIC e o erro informa
`C#` como local. Arrays Blitz (`Local a[10]`, `Field a[10]`) não atravessam o
`CS::` (`BCS1003`), como no original, que também não os aceita como parâmetro.

```blitzbasic
Type Player
  Field name$
  Field score%
End Type
<?cs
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
- Chamadas estáticas em `CS::Tipo.Método(...)` aceitam parâmetros opcionais
  finais, mas intencionalmente mantêm fora do `CS::` argumentos `ref`/`out`,
  `params`, indexadores, eventos, listas explícitas de argumentos genéricos e
  tipos de valor como `double`, `bool`, `long` e `struct` (além de `object`):
  esses recursos ficam no código C# embutido (`<?cs ?>`), mantendo a ponte
  rápida, sem boxing e com diagnósticos estáticos `BCS10xx`. Métodos C# podem
  receber as mesmas instâncias do BASIC (`BB.Types.*`) e acessar arrays `Dim`
  (`BB.Arrays.*`) diretamente.
- `CS::Tipo.Método(...)` (estático) não resolve generic type inference; use
  `CS::(instância).Método(...)` ou blocos `<?cs ?>` para métodos genéricos.
- Estruturas de controle e arrays primitivos são tratados no contrato de
  [linguagem legada](legacy-language.md). API completa de strings, renderização e
  shutdown legado completo continuam fora do subconjunto da linguagem pura.

Próximo passo: executar fixtures no compilador/runtime original e comparar casts,
formatação, fronteiras numéricas e diagnóstico de constantes.


## Evidência diferencial posterior

O milestone de objetos passou a executar a distribuição oficial Blitz3D V1.118
via Proton; consulte `original-adapter.md` e `validation.md`. A fixture de
formatação revelou que o original preserva o ponto em `1.e-004`; runtime e
folding de constantes foram corrigidos com esse dado. Esse resultado limitado
não resolve todas as fronteiras x87/CRT, valores não finitos ou encoding.
