# CLAUDE.md

SVBONY カメラ、SynScan 望遠鏡（ASCOM）、SatelliteTracker を操作する WinForms アプリ。

- 機能と構成: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
- ビルドと機能追加の手順: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)
- 進行中の開発計画（ISS 追尾の自動センタリング、マルチメーカーカメラ対応）: [docs/PLAN_ISS_AUTOGUIDE.md](docs/PLAN_ISS_AUTOGUIDE.md)
- 実運用システム（SatelliteTracker / SynScan Pro / PreviSat）の調査結果: [docs/RESEARCH_TRACKING_SYSTEM.md](docs/RESEARCH_TRACKING_SYSTEM.md)
- 映像入力基盤（新 C API `gc_*`、QHY / SVBONY / 模擬カメラ、ウィンドウ取り込み、SER 録画・再生、試験コンソール `tools/GuideCamTest/`）: [docs/GUIDE_CAMERA.md](docs/GUIDE_CAMERA.md)
- ISS の検出（Phase 3、`GcDetect.cpp`、取得スレッドで検出、画面の重ね表示と CSV ログ、動画での評価結果）: [docs/ISS_DETECTOR.md](docs/ISS_DETECTOR.md)
- 自動センタリング（Phase 4、`GuideController`・`SynScanAppClient`（UDP MoveAxis）・模擬架台 `SimMount`・`gc_SimSetObject`、閉ループ試験 `GuideCamTest autocenter`）: [docs/AUTOCENTER.md](docs/AUTOCENTER.md)
- Phase 0 実機試験（MoveAxis、V-1〜V-6）の手順と試験ツール `tools/SynScanProbe/`: [docs/TEST_V1_MOVEAXIS.md](docs/TEST_V1_MOVEAXIS.md)
- `関連資料/` は実運用中の第三者アプリとデータ。参照のみで、変更しない。

## 要点

- `SVBONY_DLL`（C++、x64、OpenCV 4.6）→ `SVBONYDLL.dll` を `SynScanControl`（C# .NET 4.7.2、x64）から P/Invoke で呼ぶ。C++/CLI は使っていない。
- DLL の関数を追加するときは `SVBONY_DLL.h`（extern "C"）、`SVBONY_DLL.cpp`、`SynScanControl/SvbonyDll.cs` の 3 か所を揃える。C++ の `long` は C# の `int` に対応する。
- カメラへの SDK 呼び出しは撮影スレッド（`FormMain.Take_proc`）に集約する。UI からは設定を保存して `isChangeSize = true` にするだけにする。
- Detector を追加するときは、`take()` の switch の case 番号とコンボボックスの項目位置を一致させる。
- ビルド:
  ```powershell
  & "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" SynScanControl.sln /p:Configuration=Debug /p:Platform=x64 /m
  ```
- ドキュメントは `docs/` に置く。
- 試験でウィンドウを取り込むときは、ユーザーのウィンドウではなく試験用に作ったウィンドウを使う。映像源の設定（`%APPDATA%\SynScanControl\video_sources.txt`）を試験で書き換えたら元に戻す。
- 新しいガイドカメラ機能は `gc_*` API（`GuideCameraApi.h` と `SynScanControl/GuideCameraDll.cs` を揃える）に追加する。既存の `open()`/`take()` は移行期間だけ残す。
- `tools/` 以下の試験ツールは .NET 8 で、sln とは別に `dotnet build` する。
