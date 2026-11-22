# Phase 0 実機試験手順: SynScan Pro への MoveAxis（V-1〜V-6）

[PLAN_ISS_AUTOGUIDE.md](PLAN_ISS_AUTOGUIDE.md) の補正出力「案 C（`MoveAxis` を SynScan Pro に直接送る）」が使えるかを決めるための試験です。検証項目の定義は [RESEARCH_TRACKING_SYSTEM.md](RESEARCH_TRACKING_SYSTEM.md) 第 6 章にあります。

最重要は **V-1**（SatelliteTracker の衛星追尾中に、別クライアントから送った `MoveAxis` が重畳されるか）です。結果で案 C か案 A（SatelliteTracker のボタン操作）かが決まります。

---

## 1. 試験ツール SynScanProbe

場所: `tools/SynScanProbe/`（.NET 8 のコンソールアプリ。本体の `SynScanControl.sln` とは別にビルドする）

### 1.1 ビルドと起動

```powershell
Set-Location D:\Original\Claude\SynScanControl\tools\SynScanProbe
dotnet build -c Release
```

```powershell
.\bin\Release\net8.0\SynScanProbe.exe
```

- 既定の接続先は UDP `127.0.0.1:11881`（SynScan Pro と同じ PC）。別 PC なら `--host <IP>`。
- 送受信はすべて `logs\SynScanProbe_<日時>.csv` に記録されます（UTC と現地時刻、往復時間 ms）。**試験後はこの CSV を残してください。**
- 起動時に `ServerVersion` を送り、応答がなければ警告を出します。

### 1.2 主なコマンド

| コマンド | 内容 |
|---|---|
| `ver` / `radec` / `azalt` / `tracking` / `status` | `ServerVersion` / `RightAscensionDeclinationGet` / `AzimuthAltitudeGet` / `TrackingGet` / `TrackTrailPointsStatusGet` |
| `clock` | `SWMountClockGet` を送り、PC の UTC（送受信の中間時刻）と並べて表示（V-6） |
| `move <axis> <rate> [秒]` | `MoveAxis,<axis>,<rate>`。axis 0 = 主軸（Az/RA）、1 = 副軸（Alt/Dec）、rate は deg/s。指定秒後に自動で rate 0（既定 5 秒、0 で無効） |
| `pulse <axis> <rate> <ms>` | 位置取得 → `MoveAxis` → ms 後に rate 0 → 0.5 秒待って位置取得。指令上の移動量と実際の ΔAz/ΔAlt・ΔRA/ΔDec を表示 |
| `stop` | 両軸に `MoveAxis,<axis>,0` |
| `watch <cmd> <ms> [回数]` | 読み取りコマンドを周期実行（Enter で中止）。例 `watch azalt 200` |
| `note <text>` | ログにメモを残す（試験の区切りに使う） |
| `raw <text>` | 任意のコマンドを送る。読み取り系（`…Get`、`ServerVersion`）と `MoveAxis` のみ |
| `help` / `quit` | |

`--exec "ver;azalt;pulse 0 0.2 1000"` や `--script file.txt` で、決まった手順を自動実行できます。

### 1.3 安全機能

- `|rate|` の上限は 1.0 deg/s（`--max-rate` で変更）。超える指令は送りません。
- `move` は既定 5 秒で自動停止します。
- `quit`、Ctrl+C、Ctrl+Break、ウィンドウを閉じる、ログオフのときは、**このツールで動かした軸にだけ** rate 0 を送ります（Ok が返るまで最大 3 回）。動かしていない軸には何も送りません。rate 0 自体が衛星追尾を止めるかどうかも V-1 の確認対象だからです。
- GOTO などの動作制御コマンドは `raw` では送れません（`raw!` が必要。通常は使わない）。
- **非常時は SynScan Pro 側の停止ボタン、または架台の電源断を優先してください。** このツールの停止は UDP なので、届かない可能性があります。

### 1.4 中継モード（V-3、V-4 用）

SatelliteTracker と SynScan Pro の間に入り、全データグラムを時刻付きで記録します。内容は変更しません。

```powershell
.\bin\Release\net8.0\SynScanProbe.exe relay --listen 11882
```

SatelliteTracker の接続設定（「Connect to IP」、Remote Port / ServerPort 欄）を `127.0.0.1` / `11882` にして接続します。`MoveAxis` は軸ごとに「rate≠0 から rate 0 まで」の時間と、指令上の移動量（分角）を `集計` 行に出します。

- SatelliteTracker が TCP で接続している場合、この中継では記録できません（UDP のみ対応）。その場合は Wireshark（Npcap のループバック取得）で 11881 番を観察します。
- **試験後は SatelliteTracker の接続先を 11881 に戻してください。**

---

## 2. 試験の前提と準備

- **日中に実施し、望遠鏡とガイド鏡にはキャップをする**（太陽を絶対に導入しない）。架台が自由に回転できるよう、ケーブルと周囲を確認する。
- SynScan Pro で架台に接続し、アライメント済み（または簡易アライメント）にする。USB 接続か Wi-Fi 接続かを記録する（V-5 に影響）。
- SatelliteTracker を SynScan Pro に接続し、試験走行（TestStartTime / カウントダウン）ができる状態にする。地平線から十分高いパスを選ぶ。
- PC の時刻同期状態を記録する:
  ```powershell
  w32tm /query /status
  ```
- SynScanProbe は 2 つ起動しておくと便利です（操作用と、`watch azalt 200` で位置を見続ける監視用）。UDP なので同時に使えます。

---

## 3. 試験手順

### V-1: 衛星追尾中の MoveAxis は重畳されるか

1. 監視用の SynScanProbe で `note V-1 準備` → `watch azalt 200` を開始する。
2. SatelliteTracker で試験走行を開始し、追尾が始まったら操作用で `status` を送る（追尾中の応答を記録）。
3. 追尾が安定したら、操作用で次を順に実行する。各手順の間は 10 秒以上あける。
   ```
   note V-1a rate0 only
   raw MoveAxis,1,0
   note V-1b pulse axis0
   pulse 0 0.2 2000
   note V-1c pulse axis1
   pulse 1 0.2 2000
   status
   ```
4. 監視側の Az/Alt の推移と SatelliteTracker の画面を見て、下の表のどれに当たるかを判定する。
5. 追尾が止まった場合は、SatelliteTracker を再開してから次へ進む。

| 判定 | 監視側の Az/Alt の推移 | 意味 |
|---|---|---|
| **重畳**（案 C 成立） | パルス中だけ追尾の動きに上乗せされ、パルス後は追尾の動きが続く（約 24 分角ずれたまま、または元の軌道に戻る） | 案 C で実装する。ずれたままか戻るかは V-4 で扱う |
| 置き換え | パルス中は追尾の動きが止まり rate 0.2 deg/s だけで動く。パルス後に追尾が再開する | 補正中に追尾が抜ける。案 C は条件付き（短いパルスなら可）。要検討 |
| 追尾停止 | パルス後、または `raw MoveAxis,1,0` の後に Az/Alt が動かなくなる | 案 C 不成立。案 A（ボタン操作）に切り替える |
| 拒否 | 応答が `Error` / `InvalidOperation` で、架台は動かない | 案 C 不成立。案 A |

`raw MoveAxis,1,0`（V-1a）で追尾が止まる場合は、rate 0 を送ること自体が危険です。案 C を採っても、本体では rate 0 の扱いを設計し直す必要があります。

### V-2: rate の単位、上限、分解能

衛星追尾はしない状態（SynScan Pro の追尾は恒星時またはオフ）で行います。追尾オフの方が差分が読みやすいです。

```
note V-2
pulse 0 0.01 3000
pulse 0 0.1 2000
pulse 0 0.5 2000
pulse 0 1.0 2000
pulse 1 0.1 2000
pulse 1 -0.1 2000
pulse 0 0.001 10000
```

- `指令上の移動量` と `ΔAz`/`ΔAlt` を比べ、rate が deg/s か、比が一定かを確認する（前後 0.5 秒の取得を含むので小さな差は出る）。
- 上限を調べるときは `--max-rate 4` などで起動し直し、`pulse 0 2.0 1000`、`pulse 0 3.0 1000` を試す。ISS のピーク角速度は 0.92 deg/s なので、補正用には 1 deg/s 程度まで使えれば十分。
- 最後の 0.001 deg/s（10 秒で 0.6 分角）で動くかどうかが分解能の目安。

### V-3: SatelliteTracker のオフセットボタンが送る rate

1. 中継モードを起動し、SatelliteTracker の接続先を `127.0.0.1:11882` にして接続する。
2. 追尾していない状態で、速度段階 0〜9 それぞれについて BtnD1p（主軸 +）を約 1 秒押して離す。D1n、D2p、D2n も一つの段階で確認する。
3. 中継のログの `MoveAxis,<axis>,<rate>` と `集計` 行から、段階 → rate（deg/s）の対応表を作る。
4. 押している間に `MoveAxis` が繰り返し送られるか（キーリピート相当）、押下時と離した時の 2 回だけかも記録する。

### V-4: オフセットは保持されるか

V-1 で「重畳」になった場合に行います。

1. 衛星追尾中に `pulse 0 0.2 2000`（約 24 分角）を送る。
2. 監視側の Az を、パルス前の追尾の延長と比べる。
   - パルス後もずれたまま → オフセットは位置として累積する（PI 制御の積分要素は不要か小さくてよい）。
   - 数秒で元の軌道に戻る → SatelliteTracker が軌道に引き戻している（常に補正を出し続ける必要がある）。
3. 中継モード経由で、SatelliteTracker のボタンを使った場合も同様に確認する（ボタンの場合の挙動と一致するか）。

### V-5: 指令から架台が動くまでの遅延

1. 監視用で `watch azalt 100` を実行しておく。
2. 操作用で `pulse 0 0.5 1000` を送る。
3. CSV で、`MoveAxis,0,0.5` の TX 時刻と、監視側で Az が変わり始めた RX 時刻の差を見る（100 ms 周期なので分解能は約 100 ms）。停止側（`MoveAxis,0,0` → Az が止まる）も同様に読む。
4. USB 接続と Wi-Fi 接続の両方で行えると良い。
5. より正確に測るには、ガイドカメラの映像（SharpCap のタイムスタンプ付き）で動き始めの時刻を読み、CSV の TX 時刻（UTC）と比べる。

`AzimuthAltitudeGet` の値は SynScan Pro が架台から読んだ位置なので、この方法には SynScan Pro の位置更新周期の遅れも含まれます。

### V-6: 時刻同期の精度

```
note V-6
clock
wait 1000
clock
wait 1000
clock
```

- 応答の書式は未確認です。応答文字列をそのまま記録し、PC UTC との差を読む。
- SatelliteTracker の `SyncSWMountClock` 実行前後で比べる。
- ISS の 100 ms の時刻ずれは約 5.5 分角の位置誤差になるので、差が 50 ms を超えるなら対策が必要です。

---

## 4. 結果記入欄

| ID | 結果 | 日付 / 接続方式 | ログ CSV |
|---|---|---|---|
| V-1 | | | |
| V-2 | | | |
| V-3 | | | |
| V-4 | | | |
| V-5 | | | |
| V-6 | | | |

結果は [RESEARCH_TRACKING_SYSTEM.md](RESEARCH_TRACKING_SYSTEM.md) 第 6 章と計画書のリスク表にも反映します。

---

## 5. 未確認の前提（試験で分かったら書き換える）

- コマンドの末尾に改行は不要（公式文書の「枠組みなし」による）。応答がない場合は `--suffix cr` や `--suffix crlf` を試す。
- `MoveAxis` の応答は `Ok,MoveAxis` の形と想定している。往復時間は応答 2 番目のフィールド（コマンド名）で送信と対応付けて計算している。
- `SWMountClockGet` と `TrackTrailPointsStatusGet` の応答書式。
- SatelliteTracker と SynScan Pro の間が UDP であること（中継モードの前提）。
