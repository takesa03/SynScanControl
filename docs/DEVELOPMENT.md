# SynScanControl 開発ガイド（ビルドと機能追加の手順）

機能の全体像は [ARCHITECTURE.md](ARCHITECTURE.md) を参照してください。

> 2026-11-23（v1.1.0）で、旧メイン画面（`FormMain`）、ASCOM、旧 SVBONY API（`SVBONY_DLL.cpp`、`SvbonyDll.cs`）、OpenCV を取り除きました。それらに関する以前の手順は Git の履歴（`v1.0.0` 以前の `docs/DEVELOPMENT.md`）にあります。

---

## 1. ビルド

### 前提

- Visual Studio 2022 以降（VS 18 Community でビルドできることを確認済み）
  - ワークロード: 「.NET デスクトップ開発」と「C++ によるデスクトップ開発」（ツールセット v143）
- 各社 SDK の `.lib` や OpenCV は**要りません。** ビルドに要るのは `include/SVBCameraSDK.h`（リポジトリに含む）だけです。
- 実機で使うときは、各社 SDK の DLL を `lib\x64\` に置く（Git 管理外）。あれば、ビルド後イベントが出力フォルダへコピーします（開発用）。
  - `SVBCameraSDK.dll`（SVBONY）、`qhyccd.dll`（QHY）、`PlayerOneCamera.dll`（Player One）
  - 置かなくても、セットアップの「SDK フォルダ追加…」で SharpCap のフォルダなどを指定すれば使えます。

### コマンドラインでのビルド

```powershell
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" SynScanControl.sln /p:Configuration=Release /p:Platform=x64 /m
```

プラットフォームは **x64 だけ**がソリューションに定義されています。ビルドのたびに `SynScanControl/revision.txt` が 1 増えます（コミットに含めます）。

### 出力

| 構成 | フォルダ | 主なファイル |
|---|---|---|
| Debug\|x64 | `SynScanControl\bin\Debug\` | `SynScanControl.exe`、`SVBONYDLL.dll`（と、`lib\x64` にあれば各社 SDK の DLL） |
| Release\|x64 | `SynScanControl\bin\Release\` | 同上 |

### 発行（配布用フォルダ）

```powershell
powershell -ExecutionPolicy Bypass -File tools\publish.ps1
```

Release をビルドし、`publish\` に `SynScanControl.exe`、`SynScanControl.exe.config`、`SVBONYDLL.dll` だけをコピーします。各社 SDK の DLL、`*.pdb` などは除きます（SDK の再配布を避けるため）。`-NoBuild` でビルドを省略、`-Out <フォルダ>` で出力先を変えられます。`publish\` は Git 管理外です。

### ビルド設定の経緯

| 変更 | 理由 |
|---|---|
| `SynScanControl.sln` で、Release\|x64 の C# プロジェクト構成を `Release|x64` に（2026-11-22） | 以前は Release の exe が AnyCPU + 32bit 優先になり、64bit の `SVBONYDLL.dll` を読み込めませんでした。 |
| `SynScanControl.csproj` の Release\|x64 で、`OutputPath` を `bin\Release\` に、`Prefer32Bit` を false に | `SVBONYDLL.dll` の出力先と揃えるためです。 |
| SVBONY SDK の `.lib` へのリンクと、OpenCV を外す（2026-11-23） | 旧 API を取り除き、SDK を同梱しない構成にしました。SVBONY の DLL は `GcSvbony.cpp` が実行時に読み込みます。 |

---

## 2. 機能追加のレシピ

### 2.1 カメラの機能を追加する（gc_* API）

[GUIDE_CAMERA.md](GUIDE_CAMERA.md) の「メーカーを追加するとき」を参照してください。C API を変えたら `GuideCameraApi.h` と `SynScanControl/GuideCameraDll.cs` の構造体を揃え、`tools/GuideCamTest` の `run SIM:0` と `stress SIM:0` で確認します。新しい .cpp は `/utf-8` 付き・プリコンパイル済みヘッダーなしでビルドします（日本語の文字列を UTF-8 で扱うため）。`GcWindow.cpp` は C++/WinRT を使うので、このファイルだけ C++17（`LanguageStandard` = `stdcpp17`）です。ウィンドウ取り込みは `windows` で ID を調べてから `run WIN:0x...`、SER は `run "SER:<パス>"` で確認します。

- C++ の `long` は 32bit なので、C# の `int` に対応させます（C# の `long` と対応させない）。
- 構造体を拡張するときは、C++ と C# でフィールドの順番・型・数を完全に揃えます。末尾に追加すると安全です。
- 例外は DLL の中で止め、C# 側に C++ 例外を出しません。

検出器（`GcDetect.cpp`）を変えたら、動画から切り出した SER で `detect "SER:<パス>" --mode point|extended --once 1 --play-speed 20 --csv <file>` を実行し、[ISS_DETECTOR.md](ISS_DETECTOR.md) §5 の検出率・処理時間と比べます。`GcDetectParams` に項目を足すときは `reserved` を減らして構造体の大きさを保ち、`GuideCameraDll.cs` と映像入力画面の設定画面（`DetectParamsView`）にも足します。

### 2.2 映像ページの設定項目を追加する

- 設定は `VideoSetupView.cs` の `BuildSidePanel`（右パネル）に、グループ（`Section`）と行（`Row`）で足します。順序は SharpCap のカメラ設定に合わせます（露出とゲイン → フレームレート → ROI → ヒストグラム）。
- 映像源が対応しない項目は、`UpdateSideVisibility` と `UpdateButtons` で隠す・無効にします（メインとウィンドウ取り込みでは露出・ゲイン・bin・ビット深度を隠す）。
- 値の保存は `VideoSession`／`VideoSourceSettings`（`video_sources.txt`）で行います。

### 2.3 SatelliteTracker のボタンを追加する

1. `SatelliteTracker_util` にハンドル用の静的フィールドを追加します。
2. `FindTargetButton` で対象ボタンを特定します（子ウィンドウの数とタイトルで判別している）。
3. `Move` に `"XX"` と `"~XX"` の case を追加します。

SatelliteTracker の画面構成が変わると、ボタンの検出が壊れます。

### 2.4 設定値を追加する

- Visual Studio で `Properties/Settings.settings` を開いて追加すると、`Settings.Designer.cs` と `App.config` が自動更新されます。
- VS を使わずに編集する場合は、**3 ファイル**（`Settings.settings`、`Settings.Designer.cs`、`App.config`）をすべて手で揃えてください。

---

## 3. 動作確認のポイント

- **ガイドカメラ:** セットアップの「2. ガイドカメラ」で映像源を開き、取得開始でプレビューと実測 fps が出る。露出・ゲイン・ROI・ビット深度の変更が反映される。実機が無いときは模擬カメラ（`SIM:0`）で確認する。
- **メインカメラ:** 「3. メインカメラ」で「ウィンドウ…」から SharpCap を選び、「領域をドラッグで選ぶ」で画像の部分を指定する。
- **SatelliteTracker:** アプリを起動し、Slewing パネルを表示した状態で、出力を「SatelliteTracker ボタン」にして試す。
- 試験の前後で `%APPDATA%\SynScanControl` の内容を元に戻す。

---

## 4. 改善候補（未着手）

- 画像の保存（FITS／PNG）。現状は SER の録画だけです。
- SVBONY の 16 ビット経路の実機確認、ストレッチの画面操作の確認（[UI_REDESIGN.md](UI_REDESIGN.md) §16）。
