# Releasing DeskPulse

版本号以 `src/App/DeskManager.cs` 中的 `AppVersion` 常量为单一来源（更新检查、控制台关于页、Release tag 保持一致）。

## 发版清单

1. 更新版本号：修改 `src/App/DeskManager.cs` 中的 `public const string AppVersion`。
2. 更新 `CHANGELOG.md`：将 `[Unreleased]` 整理为目标版本与日期。
3. 执行编译检查（严格 C# 5、`/warn:4 /warnaserror`）：
   ```powershell
   .\build.ps1
   ```
4. 真机冒烟测试：
   - 面板启动与折射玻璃渲染无闪烁、无外围残留焦点环
   - 鼠标拖拽 / 缩放 / 右键菜单 / 控制台 4 分页正常
   - 键盘快捷键（方向键 / `M` / `C` / `L`）触发焦点环，点击后立即消失
   - 贴边收起与展开、悬浮历史窗、截图保存 PNG 正常
   - `Ctrl+Alt+D` / `Ctrl+Alt+T` 全局热键正常
5. 打包便携版 `DeskPulse_Portable.zip`（包含 `DeskPulse.exe`、`DeskPulse.ico`、`README.txt`，**不要包含** `layout.json` 与 `HANDOFF.md`）。
6. 提交、打 tag（例如 `v3.1.1`），确认 GitHub Actions `Build` 通过后发布 Release 并上传 `DeskPulse_Portable.zip`。
