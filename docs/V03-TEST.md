# V0.3.0.0 開發測試

目前 public repo.json 保留 0.2.2.0；本分支沒有發布新 DLL。
- 中文介面（遊戲字型需支援中文字），English UI 可切換。
- 更新頻率、每次更新的 solver 毫秒數與 substeps（不是渲染 FPS）。
- 骨骼探針預設關閉，只支援已觀察的 Dalamud 13.0.0.16。參考台服 ClientStructs [e95eb0de7](https://github.com/yanmucorp/FFXIVClientStructs/commit/e95eb0de74e54be840b15097ef65b6b252ba3c6f)。
- 每 100 ms 嘗試複製 base partial 的已同步 ModelPose，檢查長度、指標、有限數值、根骨名稱；不執行任何 Havok sync 或動畫寫回。使用 Windows ReadProcessMemory 讀取本行程，仍可能取得不同步快照，不保證穩定性。
- 顯示模型空間正面／側面投影、關鍵骨骼位置與 quaternion。未合併頭髮等 partial、未轉世界座標、未驅動碰撞。
- 首次測試先停用 repo 安裝版並重啟遊戲，避免同名 DLL 衝突。以本機 API13 DLL 編譯，再加入 dev plugin location。先確認中文介面／預覽，再手動啟用骨骼探針。站立、轉身、跑步、躺下及地圖切換各測一次；出錯立即關閉探針。
- 本階段不涉及衣物模型變形、骨骼寫回或動態身體碰撞，亦未加入服裝獨立設定檔。
