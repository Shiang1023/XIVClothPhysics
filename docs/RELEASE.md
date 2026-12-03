# 開發、驗證與發布

## 安全分階段
1. CI 執行獨立布料 smoke tests（有限值、固定點、位移上限、參數清理），不是遊戲相容性或精細碰撞驗證。
2. 使用本機目前的台服 API13 DLL 執行 scripts/Build.ps1；或在 GitHub Actions 手動執行 API13 package workflow，提供已核對的公開 API13 SDK ZIP 與 SHA256。此 workflow 只產生 artifact，不會公開 Release。
3. 在繁中客戶端使用開發插件路徑，載入 dist/stage/XIVClothPhysics.dll，確認 /xivcloth、視窗、參數儲存、角色移動、關閉視窗、卸載、重繪及地圖切換正常。確認插件管理器可開啟主視窗，且無 OpenMainUi 驗證警告。發現錯誤停用。
4. 確認遊戲實測後才建立 GitHub Release 並上傳 dist ZIP。由經驗證的 manifest 生成 repo.json；版本、API Level、安裝與更新連結須一致。未驗證不發布。
5. 只在 main 的 repo.json 有實際可用版本後才加入 Dalamud 自訂庫。

目前不含第三方網格。現有測試布片為程式生成，未提供實際水手服碰撞、骨骼操作及渲染寫回。日後若需要使用者衣服資料，應從本機匯入，勿將原始遊戲或其他作者素材提交到公開庫。

手動公開發布範例（確認實際相容後）：
```powershell
./scripts/New-RepoEntry.ps1 -ReleaseTag 'v0.2.2.0' -PackagePath './dist/XIVClothPhysics-0.2.2.0-api13.zip'
```
腳本只寫 dist/repo.generated.json，不會自動覆蓋 main 或發布。核對已上傳 Release 的資產、下載連結及 SHA256 後才將生成檔案審核合併到根目錄 repo.json。CI 會執行 scripts/verify-repo.py，檢查已發布版本的 API、下載網址、附件 SHA256、ZIP 結構及 manifest。更新安裝庫時也須更新 scripts/verify-repo.py 所讀取的 release-lock.json。
