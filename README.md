# DeskGrupos

Grupos de atalhos na área de trabalho do Windows 11, como as pastas do celular, presos à grade de ícones do próprio Windows.

![Um grupo recolhido e o mesmo grupo aberto](previa.png)

*Imagem de um ambiente de teste, com ícones genéricos.*

## O que faz

- **Tamanho na grade:** cada grupo ocupa células inteiras da grade de ícones (1×1, 2×2, 4×2…) e pode ser redimensionado pelo canto.
- **Recolhido:** opcionalmente, o grupo fica do tamanho de um ícone, abre com um clique e fecha ao clicar fora.
- **Qualquer atalho:** programas, aplicativos da Microsoft Store, arquivos, pastas e sites. Dá para arrastar para dentro, entre grupos e de volta para a área de trabalho.
- **Várias telas:** os grupos podem ficar em qualquer monitor.
- **Aparência por grupo:** cor, opacidade, tamanho dos ícones e nomes.

## Usar

O programa é um único `DeskGrupos.exe`, sem instalação. As instruções completas estão no [LEIA-ME.txt](LEIA-ME.txt).

Os dados ficam em `%APPDATA%\DeskGrupos`.

## Compilar

Com o SDK do .NET 8:

```
dotnet publish src -c Release -f net48 -o publicar
```

O resultado é `publicar\DeskGrupos.exe`. Ele usa o .NET Framework 4.8, que já vem no Windows 11.

## Testar

```
dotnet run --project tests
```

Os testes cobrem armazenamento, grade, disposição dos ícones e nomes. A interface e a integração com o Explorer precisam ser conferidas no Windows.

## Código

| Arquivo | Papel |
| --- | --- |
| `src/Model.cs`, `src/Layout.cs` | Dados, disposição e regras, sem interface |
| `src/DesktopGrid.cs`, `src/Shell.cs`, `src/Native.cs` | Grade, ícones e integração com o Windows |
| `src/GroupWindow.cs`, `src/ExpandedWindow.cs`, `src/Tiles.cs`, `src/DragGhost.cs` | Grupos na área de trabalho e arraste |
| `src/ManagerWindow.xaml`, `src/AppPickerWindow.xaml` | Painel de cadastro e seletor de aplicativos |
