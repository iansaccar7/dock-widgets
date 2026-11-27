# Dock

Dock leve para Windows 11 que substitui a barra de tarefas, com 66 widgets ao vivo (sistema, mídia, produtividade, clima, relógios, ações e cripto). C# WinForms (.NET 10), cerca de 11–20 MB de RAM.

## Rodar

```powershell
dotnet build -c Release
.\bin\Release\net10.0-windows\Dock.exe
```

- Botão direito no dock: **Widgets…** (adicionar/remover, busca), **Configurações…** (tema Black, White, Liquid Glass, iOS Glass, Midnight; tamanho P/M/G; 12/24 h; posição; iniciar com o Windows), **Sair**.
- Arraste um widget para mudar a ordem; arraste um espaço vazio para levar o dock ao topo.
- Enquanto o dock está aberto, a barra do Windows fica escondida; ao sair, ela volta.
- Configuração em `%AppData%\Dock\config.json`.

Prévia sem abrir janela: `Dock.exe --previa saida.png [tema] [ids...]`.
