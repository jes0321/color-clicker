# Color Clicker

화면에서 정한 색이 나타나면 빠르게 클릭하는 Windows 프로그램 두 가지.

| 프로그램 | 폴더 | 쓰는 법 |
|---|---|---|
| 구역 지정 대기 (`구역지정대기.exe`) | `ColorClicker/` | 감시할 구역을 드래그로 지정하고 그 안에서 색을 찾아 클릭 |
| 실시간 좌석 (`실시간좌석.exe`) | `ColorClickerCursor/` | 좌석판 위에 마우스를 두고 F8 → 그 화면 안에서 커서와 가까운 좌석부터 클릭. ⑤ 픽셀 클릭 탭을 열어 두고 F8 → 커서 아래 한 점의 색이 바뀌는 순간 클릭 |
| mol_cancel_pro (`mol_cancel_pro.exe`) | `mol_cancel_pro/` | 구역 지정 대기를 바탕으로, 정한 시간마다 크롬 창을 닫고 링크로 다시 입장 (날짜 → 두 번째 선택 → 진행 버튼 → 그림문자를 디스코드 봇으로 받아 입력 → 녹화한 마우스 동작 → 목표 찾기). 알림은 디스코드 봇, 기다려도 다음 화면이 안 뜨면 안전장치 알림 |

mol_cancel_pro 자세한 사용법(화면 캡처 포함): [mol_cancel_pro/README.md](mol_cancel_pro/README.md)

Releases의 zip에는 exe와 함께 그때 설정(`settings.json`)이 들어 있음. 처음 켤 때 저장된 설정이 없으면 exe 옆 `settings.json`을 가져옴. 디스코드 봇 토큰은 빼 두었으니 ③ 재입장 · 그림문자 탭에서 다시 넣기. 예전 이름(nol_cancel_program)으로 저장된 설정도 그대로 가져옴.

- 단축키: F6 구역, F7 색 추출, F8 시작/정지. 두 프로그램을 동시에 켜면 나중에 켠 쪽 단축키가 안 먹음.
- 실행 파일은 Releases에 있음 (설치 필요 없음, 파일 하나).
- 연습 페이지: `test-site/seat-test.html` (`node test-site/serve.js` 후 http://localhost:8765/seat-test.html).

## 빌드

```
dotnet publish ColorClickerCursor/ColorClickerCursor.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist
```

`--selftest` 인자로 실행하면 감지 로직 자체 테스트 (종료 코드 0 = 통과).
