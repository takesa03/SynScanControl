# CLAUDE.md

ガイドカメラの映像から ISS を検出し、SynScan 架台を自動で補正するアプリ（WPF のパネルと WinForms のセットアップ）。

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

- `SVBONY_DLL`（C++、x64）→ `SVBONYDLL.dll` を `SynScanControl`（C# .NET 4.7.2、x64）から P/Invoke で呼ぶ。C++/CLI は使っていない。OpenCV は使わない。
- 各社カメラ SDK（SVBONY / QHY / Player One）は静的リンクせず、実行時に `LoadLibrary` で読み込む。リポジトリにも発行物にも含めない（`lib/` は Git 管理外、`tools\publish.ps1` が除外）。
- DLL の関数は `gc_*` API（`GuideCameraApi.h` と `SynScanControl/GuideCameraDll.cs` を揃える）に追加する。C++ の `long` は C# の `int` に対応する。
- ビルド:
  ```powershell
  & "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" SynScanControl.sln /p:Configuration=Release /p:Platform=x64 /m
  ```
- バージョン: `Major.Minor.Build.Revision`（WintecTK2_Converter と同じ方式）。Major.Minor.Build は `SynScanControl/SynScanControl.csproj` の `VersionMajorMinorBuild` を手で上げる。Revision はビルドのたびに自動で増え（MSBuild の `IncrementRevision`）、`SynScanControl/revision.txt` に保存されるのでコミットに含める。ビルド時に `obj\...\VersionInfo.g.cs` が作られるので、`AssemblyInfo.cs` にはバージョンを書かない。ウィンドウのタイトルに `v1.1.0.N` のように表示（`AppInfo.VersionText`）。機能を足したら Minor、修正だけなら Build を上げるか、ユーザーに確認する。リリースは Git のタグ（`v1.0.0` など）。
- アイコン: `SynScanControl/AppIcon.ico`。`tools/make_icon.py`（Python + Pillow）で作る。WintecTK2_Converter のデザイン（角丸の背景・線のモニター・後ろにずらした枠・星）をもとに白系統にし、画面に ISS（長いトラス・太陽電池パネル 4 組・中央のモジュール）を置いた。色を変えるときはスクリプトの色の定数を直して `python tools/make_icon.py --preview`（見本 `tools/icon_preview.png`）。exe（`ApplicationIcon`）と 3 つのウィンドウ（`AppInfo.Icon` / `AppInfo.WpfIcon`）に設定。
- 発行: `powershell -ExecutionPolicy Bypass -File tools\publish.ps1`（Release をビルドし、SDK の DLL を除いて `publish\` に集める）。
- ドキュメントは docs/ に置く。
- 試験でウィンドウを取り込むときは、ユーザーのウィンドウではなく試験用に作ったウィンドウを使う。映像源の設定（`%APPDATA%\SynScanControl\video_sources.txt`）を試験で書き換えたら元に戻す。
- 新しいガイドカメラ機能は `gc_*` API（`GuideCameraApi.h` と `SynScanControl/GuideCameraDll.cs` を揃える）に追加する。既存の `open()`/`take()` は移行期間だけ残す。
- `tools/` 以下の試験ツールは .NET 8 で、sln とは別に `dotnet build` する。
