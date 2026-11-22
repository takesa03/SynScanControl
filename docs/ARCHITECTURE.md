# SynScanControl アーキテクチャと機能一覧

SynScanControl は、次の 3 つの機器を 1 つの WinForms 画面から操作する天体撮影補助アプリです。

| 対象 | 接続方法 | 担当コード |
|---|---|---|
| SVBONY カメラ（SV305 など） | 自作 C++ DLL `SVBONYDLL.dll` → SVBONY Camera SDK v1.9.8 + OpenCV 4.6.0 | `SVBONY_DLL/SVBONY_DLL.cpp`、`SynScanControl/SvbonyDll.cs` |
| SynScan 赤道儀／経緯台 | ASCOM Platform 6.5.2 経由のドライバ `ASCOM.SynScanMobile.Telescope`（SynScan Pro アプリ） | `SynScanControl/Ascom_util.cs` |
| SatelliteTracker（外部 Windows アプリ） | Win32 API でウィンドウ内のボタンを探して、マウスメッセージを送る | `SynScanControl/SatelliteTracker_util.cs` |

構成図は [../概要.png](../概要.png) にあります。

---

## 1. ソリューション構成

```
SynScanControl.sln
├── SVBONY_DLL/            C++ ネイティブ DLL（出力名: SVBONYDLL.dll、x64 のみ）
│   ├── SVBONY_DLL.h       エクスポート関数と構造体の宣言（extern "C"）
│   ├── SVBONY_DLL.cpp     カメラ制御・画像処理・物体検出の本体（約 1,240 行）
│   ├── dllmain.cpp / pch.* / framework.h / targetver.h   VS テンプレート
│   ├── GuideCameraApi.h   新しい映像入力 C API（gc_*、Phase 1〜3。カメラ、ウィンドウ取り込み、SER、ISS の検出）
│   ├── GcCamera.h / GcEngine.cpp / GcQhy.cpp / GcSvbony.cpp / GcSim.cpp / GcWindow.cpp / GcSer.cpp   その実装（docs/GUIDE_CAMERA.md）
│   └── GcDetect.cpp       ISS の検出器（docs/ISS_DETECTOR.md）
├── SynScanControl/        C# WinForms アプリ（.NET Framework 4.7.2、x64）
│   ├── Program.cs         エントリポイント（FormMain を起動）
│   ├── FormMain.cs        画面のイベント処理とタイマー
│   ├── FormMain.Designer.cs  画面レイアウト（デザイナー生成）
│   ├── SvbonyDll.cs       SVBONYDLL.dll の P/Invoke 宣言と構造体
│   ├── GuideCameraDll.cs  gc_* API の P/Invoke とラッパー（GuideCamera）
│   ├── FormGuideCamera.cs 映像入力画面（ガイド用とメイン用。メイン画面下のボタンで開く）
│   ├── VideoSession.cs    映像源 1 つ分の処理（画面から分けたもの。役割ごとに 1 つ）
│   ├── AutoCenterSession.cs 自動センタリングの処理（制御部、接続、校正、設定の保存）
│   ├── FormAutoCenter.cs  自動センタリングの画面
│   ├── VideoSourceSettings.cs 映像源ごとの設定の保存（%APPDATA%\SynScanControl\video_sources.txt）
│   ├── Ascom_util.cs      ASCOM 望遠鏡制御
│   ├── SatelliteTracker_util.cs  SatelliteTracker の遠隔操作
│   └── Properties/Settings.settings  保存設定
├── include/SVBCameraSDK.h SVBONY SDK のヘッダー
├── lib/x64, lib/x86       SVBONY SDK の .lib / .dll
├── opencv/                OpenCV 4.6.0 ビルド済みパッケージ（Git 管理外）
├── packages/              NuGet（ASCOM.Platform 6.5.2）
└── tools/                 試験ツール（.NET 8、sln 外）: SynScanProbe（MoveAxis）、GuideCamTest（gc_* API）
```

- `SynScanControl` は `SVBONY_DLL` にビルド依存しています（sln の ProjectDependencies）。
- `SVBONYDLL.dll` は `SynScanControl\bin\$(Configuration)\` に直接出力されます。ビルド後イベントで `SVBCameraSDK.dll` と `opencv_world460(d).dll` も同じフォルダへコピーされます。
- C# から C++ への呼び出しは `[DllImport("SVBONYDLL.dll")]` だけで、C++/CLI は使っていません（README の「C++/CLI」という記載は実態と異なります）。

---

## 2. 画面と機能

### 2.1 カメラ（SVBONY Camera）

| UI | ハンドラ | 処理 |
|---|---|---|
| Test | `buttonTest_Click` | `SvbonyDll.test()`。コンソールで 1 枚撮影し、`waitKey(0)` で待つ単体テスト。 |
| Start | `buttonStart_Click` | `open()` → `getParams()` で Gain／Exposure スライダーの範囲を設定 → 解像度変更を予約 → `timer1` を開始。 |
| Stop | `buttonStop_Click` | `timer1` を停止 → `close()`。 |
| Resolution + Change | `buttonChangeSize_Click` | ROI サイズ（1920x1080〜320x320 の 7 種類）を予約し、`isChangeSize = true` にする。 |
| Gain（スライダー／テキスト） | `trackBarGain_Scroll`、`textBoxGain_KeyPress` | 設定を保存して `isChangeSize = true`。 |
| Exposure [ms]（スライダー／テキスト） | `trackBarExposure_Scroll`、`textBoxExposure_KeyPress` | 設定を保存し、`timer1.Interval = 露出 + Svbony_Interval_Add` にして `isChangeSize = true`。 |
| Detector | `comboBoxDetector_SelectedIndexChanged` | `setDetector(index)`。次のフレームから検出処理が切り替わる。 |
| WhiteBalance | `buttonWB_Click` | `whiteBalance()` → `SVBWhiteBalanceOnce`。 |

画像は WinForms 上には表示されません。DLL 内の OpenCV HighGUI ウィンドウ（`"SV305"` と `"Histogram"`）に表示されます。

#### Detector の一覧（コンボボックスの順番 = `detectorIndex`）

| index | 表示名 | C++ 関数 | 内容 |
|---|---|---|---|
| 0 | none | — | 検出なし |
| 1 | HOG | `testHog()` | HOG による人物検出 |
| 2 | SimpleBlob | `testSimpleBlob()` | ブロブ検出（コメントに「動かない」とある） |
| 3 | FAST | `testFast()` | FAST コーナー検出 |
| 4 | EiganValueFeature | `testGoodFeatures(false)` | Shi-Tomasi 特徴点 |
| 5 | HarrisFeature | `testGoodFeatures(true)` | Harris 特徴点 |
| 6 | SIFT | `testSift()` | SIFT 特徴点 |
| 7 | PyrLK(OpticalFlow) | `testPyrLK()` | 前フレームとのオプティカルフロー |
| 8 | MaxObject | `testMaxObject()` | 最大輪郭の重心と移動ベクトル（開発中） |

### 2.2 望遠鏡（SynScan / ASCOM）

| UI | ハンドラ | 処理 |
|---|---|---|
| SynScan | `buttonSynScan_Click` → `Ascom_util.SynScanTest()` | 初回は ASCOM Chooser でドライバを選ぶ（`ASCOM.SynScanMobile.Telescope` のみ許可）。押すたびに接続と切断が切り替わる。接続中はプロパティ一覧を `textBoxSynScanInfo` に出し、`timer2` を開始する。 |
| timer2（既定 500ms） | `timer2_Tick` → `Ascom_util.UpdateUI()` | `FormMain.UpdateTelescopeInfo(T, U)` で UTC、方位角、高度、赤経、赤緯、Slewing、Tracking の状態を更新する。 |
| Up / Down / Left / Right | `button_MouseDown` / `button_MouseUp` | 押すと `Ascom_util.Move("U")`、離すと `Move("~U")`。U/D は副軸 ±1、L/R は主軸 ∓1 / ±1 の `MoveAxis`（速度は固定値 1）。 |
| ASCOM Test | `Ascom_util.DriverAccessExamples()` | ASCOM テンプレート由来のデモ（通常は使わない）。 |

### 2.3 SatelliteTracker

SatelliteTracker は Sky-Watcher 製の外部アプリ（v0.25）です。SynScan Pro と SynScan App Protocol で通信しています。調査結果は [RESEARCH_TRACKING_SYSTEM.md](RESEARCH_TRACKING_SYSTEM.md) を参照してください。

| UI | ハンドラ | 処理 |
|---|---|---|
| SatelliteTracker | `SatelliteTracker_util.FindSatelliteTracker()` | プロセス名 `SATELLITETRACKER`（設定値）のメインウィンドウから、タイトル `"Slewing"` の子ウィンドウを探す。子ボタンの数（5 個なら方向パッド、4 個なら速度ボタン）でボタンのハンドルを特定する。 |
| Up/Down/Left/Right/SpdUp/SpdDown | `buttonSatellite_MouseDown/Up` | 押すと `WM_LBUTTONDOWN`、離すと `WM_LBUTTONUP` を対象ボタンへ `SendMessage` する。Tag は `U/D/L/R/SU/SD`。 |

---

## 3. 処理の流れ（カメラ）

```mermaid
sequenceDiagram
    participant UI as FormMain (UIスレッド)
    participant Task as Take_proc (スレッドプール)
    participant DLL as SVBONYDLL.dll
    participant SDK as SVBCameraSDK

    UI->>DLL: open()
    DLL->>SDK: Open / ROI 800x600 / RAW8 / SoftTrigger / StartVideoCapture
    UI->>DLL: getParams(ref param)
    loop timer1 (露出 ms + 250ms)
        UI->>Task: new Task(Take_proc).Start() → .Result で待機
        Task->>DLL: take(ref data)
        DLL->>SDK: SendSoftTrigger → GetVideoData
        DLL->>DLL: Bayer GB→BGR, 検出処理(detectorIndex), imshow, ヒストグラム表示
        alt isChangeSize
            Task->>DLL: setSize / setGain / setExposure(ms*1000=µs) / getParams
        end
    end
    UI->>DLL: close()
```

要点:

- **パラメータ変更は撮影スレッドでまとめて反映します。** UI 側は設定値を保存して `isChangeSize = true` を立てるだけです。実際の `setSize`／`setGain`／`setExposure` は `Take_proc` 内で `take()` の直後に呼ばれます。SDK への呼び出しを撮影スレッドに集約するための設計です。
- 露出の単位: UI と設定は **ms**、DLL と SDK は **µs**（`*1000`、`/1000` で変換）。
- `timer1_Tick` は `take_task.Result` を読むため、**UI スレッドは 1 フレームの処理が終わるまでブロックされます**（`Application.DoEvents()` で一部を補っている）。
- `take()` の戻り値 `SvbonyDllTestData` は画像ではなく、`test1 = 撮影回数`、`test2 = gain`、`test3 = exposure` のデバッグ値です。画像データは C# 側へ渡していません。

---

## 4. DLL エクスポート API（`SVBONY_DLL.h`）

以下は既存の API です（SVBONY 専用、最初の 1 台を開く）。Phase 1〜2 で追加した `gc_*` API（マルチメーカーのカメラ、ウィンドウ取り込み、SER）は [GUIDE_CAMERA.md](GUIDE_CAMERA.md) を参照してください。`SVBCameraSDK.dll` は遅延ロードに変えたので、既存 API を呼んだときに初めて必要になります。

| C++ シグネチャ | C# 宣言（`SvbonyDll.cs`） | 戻り値 | 備考 |
|---|---|---|---|
| `int fnSVBONYDLL(void)` | `int fnSVBONYDLL()` | 常に 0 | テンプレート |
| `int test(void)` | `int test()` | SVB_ERROR_CODE | 単体テスト（ブロッキング） |
| `int open(void)` | `int open()` | 0=成功。二重オープン時は `SVB_ERROR_VIDEO_MODE_ACTIVE` | 最初に見つかったカメラを開く |
| `int take(SvbonyDllTestData*)` | `int take(ref SvbonyDllTestData)` | SVB_ERROR_CODE。未オープン時は `SVB_ERROR_CAMERA_CLOSED` | 1 フレームを撮影・処理・表示 |
| `int getParams(SvbonyDllParamData*)` | `int getParams(ref SvbonyDllParamData)` | 常に `SVB_SUCCESS` | 下の既知の問題を参照 |
| `int setSize(int w, int h)` | `int setSize(int, int)` | | ROI を中央に配置。バッファ再確保は次の `take` で行う |
| `int setGain(int)` | `int setGain(int)` | | min/max にクランプ、Auto は OFF |
| `int setExposure(long)` | `int setExposure(long)` ⚠ | | 単位は µs。C# の `long` は 64bit、C++ の `long` は 32bit |
| `void setDetector(int)` | `int setDetector(int)` ⚠ | 不定 | C# 側の戻り値は使わないこと |
| `int close(void)` | `int close()` | | `destroyAllWindows` も実行 |
| `void whiteBalance(void)` | `int whiteBalance()` ⚠ | 不定 | 同上 |

構造体 `SvbonyDllParamData` の C++ 側 `long exposure*` は Windows では 32bit なので、C# 側の `int` と一致します。

---

## 5. 設定（`Properties/Settings.settings`）

| 名前 | スコープ | 既定値 | 用途 |
|---|---|---|---|
| `SatelliteTracker_Caption` | Application | `SATELLITETRACKER` | 探すプロセス名 |
| `Svbony_Interval_Add` | Application | 250 | `timer1` の間隔 = 露出[ms] + この値 |
| `Ascom_Interval` | Application | 500 | `timer2` の間隔 [ms] |
| `Exposure_Max` | Application | 5000 | 露出スライダーの上限 [ms] |
| `Gain` | User | 0 | 最後のゲイン（文字列） |
| `Exposure` | User | 250 | 最後の露出 [ms]（文字列） |
| `ChangeSizeIndex` | User | 3 | 解像度コンボの選択位置 |
| `Detector` | User | FAST | Detector コンボの表示文字列（データバインド） |

---

## 6. 既知の問題・注意点

機能追加の前に知っておくべき既存の挙動です（今回は未修正）。

1. **`getParams` の `width_max`／`height_max` が設定されない。** `SVBGetCameraProperty` が失敗した分岐の中でしか代入されません（`SVBONY_DLL.cpp` の `getParams` 内）。最大解像度を使う機能を作るときは修正が必要です。
2. **`getParams` は常に `SVB_SUCCESS` を返します。** 途中のエラーは戻り値に出ません。
3. **戻り値型の不一致。** `setDetector`／`whiteBalance` は C++ では `void`、C# では `int` です。`setExposure` の引数は 64bit と 32bit で不一致ですが、x64 ではレジスタ渡しなので実害はありません。
4. **UI のブロック。** `timer1_Tick` が `Task.Result` で撮影完了を待つため、長い露出中は UI が固まります。
5. **OpenCV ウィンドウのスレッド。** `imshow`／`pollKey` は毎回別のスレッドプールスレッドで実行されます。HighGUI のウィンドウは作成したスレッドのメッセージループに依存するため、表示の不具合が出たら疑ってください。
6. **`testMaxObject` の例外。** 条件に合う輪郭が無いと `contours.at(-1)` で例外が出ます（関数内で捕捉）。
7. **`Ascom_util.Move` は接続前に呼ぶと例外になります。** `T` の null チェックがありません。
8. **`FindSatelliteTracker`** はプロセスが無いと `searchWin[0]` で例外になり、メッセージボックスで通知します（想定内の動作）。
9. **Release ビルドの `assert` は無効**なので、SDK のエラーは見落とされることがあります。
10. **`buttonTake_Click` は中身がすべてコメントアウト**されています（画面上にボタンもありません）。
