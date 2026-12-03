# XIVClothPhysics

FFXIV 繁中服 Dalamud API13 衣物物理研究專案。

**目前：v0.2.2.0 開發預覽，尚待重新編譯及實機驗證，尚未發布可安裝插件。**
前版 v0.2.1.0 已由使用者在繁中服 Dalamud 13.0.0.16 完成初步載入與操作測試；v0.2.2.0 修正主視窗開啟事件未註冊的驗證警告。
只在插件視窗模擬兩片自行生成的測試布料；讀取本機角色位置及 yaw，不修改遊戲模型、記憶體、骨架或遊戲檔案。無資料上傳。躺姿為合成姿勢，不是遊戲骨骼姿勢。第三方插件可能違反遊戲使用規範。

## 目標
- 可調重力、拉伸、彎曲、阻尼、慣性、碰撞距離、迭代次數及碰撞開關。
- XPBD 距離約束、近似彎曲、簡化軀幹及粒子碰撞。
- 後續研究實際姿勢讀取、專用衣襟骨骼及安全的逐幀輸出；尚未實作。
- 公開 repo 不包含 FF14、Bibo+、YAS、Tiramisu2 或使用者衣物網格與骨架等第三方素材。

## 開發
.NET 9 SDK；台服 API13 本機 Dalamud DLL。獨立物理測試不需要遊戲：
```powershell
dotnet run --project tests/Cloth.Smoke -c Release
```
編譯插件（Windows）：
```powershell
./scripts/Build.ps1 -DalamudLibPath 'C:\path\to\API13'
```
成功後 ZIP 和 DLL 位於 dist。先以開發插件載入 DLL，聊天指令 /xivcloth。詳細見 [開發及發布流程](docs/RELEASE.md)。

## 安裝庫
https://raw.githubusercontent.com/Shiang1023/XIVClothPhysics/main/repo.json

目前開發分支的 repo.json 為空陣列，沒有可安裝項目。只有通過 API13 編譯及實機驗證的版本才會加入。不要使用最新版國際服 SDK 代替台服 API13。

參考： https://dalamud.dev/versions/v13/ 、 https://doi.org/10.1145/2994258.2994272
