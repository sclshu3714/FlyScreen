# FlyScreen.Ui（玄鸟控件库）

独立跨平台 UI 库：主题 / 图标 / 控件。能力对标 [WPF-UI](https://github.com/lepoco/wpfui)。

- 架构：[docs/architecture.md](docs/architecture.md)
- 对标进度：[docs/wpfui-parity.md](docs/wpfui-parity.md)

```bash
dotnet build FlyScreen.Ui.sln

# Windows 三端 Gallery
dotnet run --project samples/FlyScreen.Ui.Gallery
dotnet run --project samples/FlyScreen.Ui.Gallery.Avalonia
dotnet run --project samples/FlyScreen.Ui.Gallery.Maui -f net10.0-windows10.0.19041.0
```
