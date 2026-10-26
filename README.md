# Color Clicker

화면에서 정한 색이 나타나면 빠르게 클릭하는 Windows 프로그램 두 가지.

| 프로그램 | 폴더 | 쓰는 법 |
|---|---|---|
| 구역 지정 대기 (`구역지정대기.exe`) | `ColorClicker/` | 감시할 구역을 드래그로 지정하고 그 안에서 색을 찾아 클릭 |
| 실시간 좌석 (`실시간좌석.exe`) | `ColorClickerCursor/` | 좌석판 위에 마우스를 두고 F8 → 그 화면 안에서 커서와 가까운 좌석부터 클릭. ⑤ 픽셀 클릭 탭을 열어 두고 F8 → 커서 아래 한 점의 색이 바뀌는 순간 클릭 |

- 단축키: F6 구역, F7 색 추출, F8 시작/정지. 두 프로그램을 동시에 켜면 나중에 켠 쪽 단축키가 안 먹음.
- 실행 파일은 Releases에 있음 (설치 필요 없음, 파일 하나).
- 연습 페이지: `test-site/seat-test.html` (`node test-site/serve.js` 후 http://localhost:8765/seat-test.html).

## 빌드

```
dotnet publish ColorClickerCursor/ColorClickerCursor.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist
```

`--selftest` 인자로 실행하면 감지 로직 자체 테스트 (종료 코드 0 = 통과).
