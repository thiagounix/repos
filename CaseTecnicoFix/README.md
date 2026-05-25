# Case Tecnico FIX 4.4 - C# .NET 8

Implementacao do case com duas aplicacoes C# que se comunicam via FIX 4.4, com foco em:

- aderencia completa ao enunciado
- fluxo ponta a ponta funcional
- robustez e programacao defensiva
- codigo limpo e organizado
- testes automatizados das regras centrais

## Escopo Atendido

1. `OrderGenerator`
- Frontend com formulario de ordens
- Validacao de campos obrigatorios
- Envio de `NewOrderSingle` (FIX 4.4)
- Exibicao do retorno (`ExecutionReport`) para o usuario

2. `OrderAccumulator`
- Recebimento de ordens via FIX
- Validacao defensiva da mensagem recebida
- Calculo de exposicao por simbolo
- Aplicacao do limite por simbolo
- Retorno de `ExecutionReport` com `ExecType=New` ou `ExecType=Rejected`

## Estrutura da Solucao

- `src/OrderGenerator` (Web App / Razor Pages)
- `src/OrderAccumulator` (Worker Service / FIX acceptor)
- `tests/CaseTecnicoFix.Tests` (xUnit)

## Regras de Negocio

- Simbolos permitidos: `PETR4`, `VALE3`, `VIIA4`
- Lado: `Compra` ou `Venda`
- Quantidade: inteiro positivo menor que `100000`
- Preco: decimal positivo, multiplo de `0.01` e menor que `1000`
- Exposicao: `compras - vendas`
- Limite por simbolo: `R$ 100.000.000`
- Dentro do limite: aceita e atualiza exposicao
- Acima do limite: rejeita e nao altera exposicao

## Arquitetura e Boas Praticas

- Injecao de dependencia nos dois projetos
- Uso de `ILogger` para eventos relevantes
- Uso de `IHostedService` para ciclo de vida das sessoes FIX
- Separacao de responsabilidade:
- validacao de entrada no `OrderGenerator`
- validacao e regra de negocio no `OrderAccumulator`
- transporte FIX isolado nas classes de infraestrutura
- Sem uso de API obsoleta do QuickFIX/n

## Robustez (Programacao Defensiva)

- Front valida antes de enviar
- Back valida novamente (nao confia na entrada externa)
- Tratamento de campos FIX ausentes e com formato invalido
- Tratamento resiliente de falhas inesperadas no processamento
- Ordens rejeitadas nao alteram estado da exposicao

## Como Executar

### Pre-requisito

- SDK .NET `8.0.421` (fixado em `global.json`)

### Build e testes

```bash
dotnet restore
dotnet build -c Release
dotnet test -c Release
```

### Subir as aplicacoes

Terminal 1:

```bash
dotnet run --project .\src\OrderAccumulator\OrderAccumulator.csproj --configuration Release
```

Terminal 2:

```bash
dotnet run --project .\src\OrderGenerator\OrderGenerator.csproj --configuration Release --launch-profile OrderGenerator
```

Abrir no navegador:

- `http://localhost:5225`

## Roteiro de Validacao Manual

1. Ordem valida:
- `PETR4`, `Compra`, `100`, `10,50`
- Esperado: `ExecType=New`

2. Ordem para exceder limite:
- Enviar primeiro `PETR4`, `Compra`, `99999`, `999,99`
- Em seguida `PETR4`, `Compra`, `10`, `300,00`
- Esperado na segunda: `ExecType=Rejected`

3. Ordem invalida:
- Exemplo: simbolo `ABCD1`
- Esperado: erro de validacao no frontend e sem envio FIX

## Testes Automatizados

- Projeto: `tests/CaseTecnicoFix.Tests`
- Framework: `xUnit`
- Cobertura:
- validacao de ordens (`OrderGenerator` e `OrderAccumulator`)
- regra de exposicao (aceite, rejeicao, preservacao de estado)

Estado atual:

- `18` testes passando

## Checklist Final de Avaliacao

- [x] Aderencia ao enunciado
- [x] Funcionamento ponta a ponta
- [x] Facilidade de execucao
- [x] Qualidade de codigo
- [x] Boas praticas e arquitetura
- [x] Robustez (validacoes e resiliencia)
- [x] Clareza e organizacao
- [x] Testes como diferencial

## Observacoes

- Logs e stores FIX (`fix_log` e `fix_store`) sao artefatos de runtime.
- `bin` e `obj` sao artefatos de compilacao.
