# Empire · 断冠之誓

Empire 的游戏主线是 **Godot .NET / C#**。项目、战役、战斗和画面都从 [`godot/`](godot/) 进入。
旧 TypeScript 游戏、编辑器应用及其发布方式保留在 [`archive` 分支](https://github.com/Tangerg/empire/tree/archive)，不再是主线产品。

## 开发与运行

安装 **Godot 4.6.3 .NET** 和 **Microsoft .NET SDK 8**。在 Godot .NET 编辑器导入 `godot/project.godot`，或执行：

```sh
dotnet build godot/Empire.csproj
godot --path godot
```

第二条命令须用 Godot 的 **.NET** 版可执行程序。导出相关说明见 [运行与打包](godot/docs/RUN-AND-PACKAGE.md)。
本版本采用 [1920×1080、16:9 唯一制作和验收标准](PROJECT_RULES.md#current-godot-release-visual-standard)。

## 验证与项目边界

- [Godot 项目说明](godot/README.md)记录原生检查、战役支持和未验证范围。
- [项目规则](PROJECT_RULES.md)与 [工程约定](AGENTS.md)适用于当前主线。
- `tools/godot/` 是开发工具；`packages/` 及少量 npm 依赖保留给 Godot 的历史差分基准、数据导出和现有内容来源，不参与游戏运行或发布。普通开发和玩游戏，不需要启动 npm 应用。
- 重新生成旧菜单对照数据时，需要旧源提交对象；浅克隆可以先运行 `git fetch origin archive`。这不影响 Godot 的常规构建和运行。
