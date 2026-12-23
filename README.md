# MyMuse

Meta Muse Glimmer 1.5 30B를 Windows PC에서 실행하는 한국어 데스크톱 앱입니다. WPF 화면과 로컬 llama.cpp 서버로 구성한 시험판입니다. [전체 개발 계획](DEVELOPMENT_PLAN.md)과 [릴리스](https://github.com/dmjeong/mymuse/releases)를 참고하세요.

## GitHub에서 소스 ZIP을 받아 실행하기

1. 다른 Windows x64 PC에서 저장소에 접근할 수 있는 GitHub 계정으로 로그인합니다. **main → Code → Download ZIP**을 누르거나 [최신 소스 ZIP](https://github.com/dmjeong/mymuse/archive/refs/heads/main.zip)을 받으세요.
2. 압축을 **모두 풀고** `mymuse-main` 폴더에서 **Run-MyMuse.cmd**를 더블클릭합니다. Git과 Visual Studio는 설치하지 않아도 됩니다.
3. 설치된 .NET 10 이상 SDK를 자동으로 사용합니다. 호환 SDK를 찾지 못할 때만 **Y**를 눌러 Microsoft 공식 .NET 10 SDK를 받습니다. 약 304 MB를 내려받아 SHA-512를 확인한 뒤 `%LOCALAPPDATA%\MyMuse\tools`에 풉니다. 관리자 권한 없이 현재 사용자만 사용합니다.
4. NuGet 패키지를 복원하고 앱을 빌드하는 동안 창을 열어 두세요. 완료되면 MyMuse가 열립니다. 다음 실행 때도 같은 `Run-MyMuse.cmd`를 사용합니다. 폴더에 쓰기 권한이 있어야 합니다.
5. 코드 탐색과 Windows OCR은 바로 쓸 수 있습니다. AI 답변을 받으려면 아래 **모델 및 설정** 안내를 따르세요. SDK와 모델은 별도입니다.

처음에는 인터넷 연결이 필요합니다. 이전 ZIP에 실행 스크립트가 없다면 위의 **최신 소스 ZIP**을 새로 받으세요. 회사 PC에서 다운로드가 제한되면 [.NET 10 SDK Windows x64](https://dotnet.microsoft.com/ko-kr/download/dotnet/10.0)를 먼저 설치한 후 다시 실행할 수 있습니다.

### SDK 버전 오류가 표시될 때

앱의 대상은 .NET 10입니다. 프로젝트에서 빌드용 SDK 버전을 고정하지 않습니다. .NET 11 SDK만 있는 PC에서도 `Run-MyMuse.cmd`를 사용할 수 있습니다. .NET 10 데스크톱 런타임이 없으면 스크립트가 앱 폴더에 해당 런타임을 함께 빌드합니다.

이전 ZIP에 포함된 `global.json`이 남아 있으면 Visual Studio를 닫고 최신 ZIP을 **새 폴더**에 푸세요. 기존 작업을 유지하려면 `MyMuse.sln` 바로 옆의 이전 MyMuse 배포본에서 온 `global.json`만 지운 뒤 다시 여세요. 계속 오류가 나면 해당 폴더에서 `dotnet --info`와 `dotnet --list-sdks`로 선택된 SDK와 설치 목록을 확인하세요. [SDK 선택 규칙](https://learn.microsoft.com/ko-kr/dotnet/core/tools/global-json)에 따라 상위 폴더의 설정도 적용될 수 있습니다.

### Visual Studio에서 직접 실행하기

[Visual Studio 2026의 .NET 데스크톱 개발 워크로드와 .NET 10](https://learn.microsoft.com/ko-kr/dotnet/desktop/wpf/get-started/create-app-visual-studio)을 설치합니다. **MyMuse.sln**을 열고 **MyMuse**를 시작 프로젝트로 지정한 후 **F5**를 누릅니다. `Smoke`는 테스트용입니다. .NET 10 SDK가 설치되어 있다면 소스 폴더의 터미널에서도 실행할 수 있습니다.

~~~powershell
dotnet run --project .\MyMuse.csproj -c Release
~~~

![프로젝트 탐색기와 코드, 첨부 이미지, 답변과 변경안을 함께 표시하는 MyMuse](output/analysis.png)

위 화면은 주문 오류 예제와 테스트용 응답을 넣어 Windows 앱에서 렌더링했습니다. [첫 화면](output/window.png)과 [라이트 테마](output/light.png)도 볼 수 있습니다.

## 실행 파일과 모델 설정

1. Windows 10 2004 이상 x64가 필요합니다. Windows 11 x64와 최신 NVIDIA 드라이버를 권장합니다. 목표 장비는 RTX 4000 Ada 20GB, RAM 32GB, 여유 디스크 25GB 이상입니다. 실제 장비에서 성능과 VRAM을 측정하기 전까지 지원을 보장하지 않습니다.
2. 소스에서 이미 실행했다면 3단계로 이동합니다. 빌드된 앱을 사용할 때는 릴리스 ZIP의 SHA-256을 확인하고 일반 사용자 폴더에 모두 풉니다. MyMuse.exe를 실행합니다. 시작 메뉴 바로가기가 필요하면 압축을 푼 폴더의 Install.ps1을 PowerShell에서 실행합니다. 관리자 권한은 필요 없습니다. 시험판에는 코드 서명이 없습니다.
3. **모델 및 설정**에서 충분한 공간이 있는 폴더를 선택하고 16384로 시작합니다. **누락 파일 다운로드 및 시작**을 누르면 Meta의 텍스트 GGUF 약 15.7GB와 Windows CUDA 12.4용 엔진 ZIP 두 개 약 0.8GB를 받습니다. 이미지 옵션은 약 1.66GB, 다국어 E5는 약 488MB가 추가됩니다. 다운로드 중 중지를 누르면 다음 시도에서 서버가 지원할 경우 이어받습니다.
4. 파일 검증 후 앱이 엔진을 시작합니다. 다음부터는 **모델 시작**만 누르거나 자동 시작을 켭니다. 메모리 부족 시 다른 GPU 앱을 닫고 8192로 낮춰 보세요. 검증에 실패한 파일은 별도 보관 후 다시 받으세요. 처음부터 오프라인 설치하려면 [고정된 파일명과 해시](Assets.cs)에 맞춰 GGUF와 원본 ZIP을 한 폴더에 복사하고 **로컬 파일 검증 및 시작**을 누르세요. E5는 onnx 하위의 두 파일을 같은 폴더 루트에 둡니다.

## 0.4.0에서 코드와 화면 함께 분석하기

1. **프로젝트 열기**로 폴더를 지정하거나 **코드 파일 추가**를 누릅니다. 파일과 폴더를 창에 끌어놓아도 됩니다. 왼쪽 트리에서 파일을 열면 가운데에 읽기 전용 탭이 생깁니다. 돋보기에서 함수명, 오류 문구, 관련 선언과 사용 위치를 검색합니다. 디스크의 원본이 바뀌면 탐색기의 **소스 새로 고침**을 누르세요.
2. **Ctrl+V**로 오류 화면을 붙여넣거나 **이미지 열기**에서 최대 4장을 고릅니다. 캡처를 두 번 누르면 확대됩니다. **영역 · OCR**에서 필요한 부분을 드래그하고 **선택 영역 적용 및 다시 읽기**를 누르세요. 문자는 직접 수정할 수도 있습니다. 이미지가 두 장 이상이면 비교 버튼을 눌러 현재 이미지와 다음 이미지를 나란히 봅니다.
3. **문제 원인 찾기**를 누르거나 “주문 버튼을 누르면 404가 떠. 화면과 소스에서 원인을 찾고 최소 수정안과 확인 방법을 알려 줘.”처럼 질문합니다. 자료가 있을 때 빈 질문을 보내면 자료 유형에 맞는 질문을 사용합니다. 입력창 하단의 **빠른 분석** 메뉴에서 정밀 분석과 전체 코드 검토를 설정합니다.
4. 가장 최근 답변에서 인용 번호나 아래쪽 파일 버튼을 누르면 해당 코드, 캡처, 문서 구간이 열립니다. 코드의 행 번호가 인용 구간에서 확인되면 해당 줄을 강조합니다. **분석 근거**에서는 검색한 원문 전체 목록을 볼 수 있습니다. 인용 번호가 맞아도 모델의 결론이 틀릴 수 있습니다.
5. 양쪽 패널과 이미지 경계선을 끌어 크기를 바꿉니다. 상단 해 또는 달 아이콘으로 테마를 전환합니다. 테마와 분할 크기, 탐색기 표시 여부는 사용자 데이터 폴더의 workspace.json에 저장합니다.

| 단축키 | 동작 |
| --- | --- |
| Ctrl+K | 파일 및 명령 검색. `orders.ts:12`를 입력해 12행으로 이동 |
| Ctrl+B, Ctrl+L | 각각 탐색기와 분석 창 열기 또는 닫기 |
| Ctrl+Shift+L | 선택한 소스의 경로와 줄 범위를 질문에 추가 |
| Ctrl+W | 현재 소스 탭 닫기. 분석 대상에서는 유지 |
| Ctrl+N | 새 대화로 전환하고 첨부 해제 |
| Esc | 변경안 검토 닫기 |

### 분석 모드와 범위

- 기본 모드는 질문과 OCR에서 파일명, 행 번호, 식별자를 찾아 관련 소스를 우선 배치합니다. C#은 Roslyn 구문 트리로 선언과 구문 오류를 표시합니다. Python, JavaScript, TypeScript, Java, C/C++ 등은 선언 패턴과 이름으로 후보를 찾습니다. 이름 일치는 실제 호출을 보장하지 않습니다. 프로젝트를 빌드하거나 실행하지 않습니다.
- **정밀 분석**은 Glimmer에 높은 추론 강도를 요청하고 답변에 3,072~4,096토큰을 확보합니다. **전체 코드 검토**는 불러온 모든 코드 구간을 읽습니다. 길면 구간별로 검토하고 마지막에 이미지와 함께 통합합니다. 중간 검토가 길이 제한에 걸리거나 출처 번호가 맞지 않으면 중단합니다. 작은 폴더부터 시도하세요.
- 모델을 시작하기 전에도 코드 탐색과 Windows OCR을 쓸 수 있습니다. **모델 및 설정 → 이미지 입력 사용**을 켜야 모델이 이미지 자체를 봅니다. 꺼진 경우 인식된 문자만 사용합니다. Windows OCR 언어 팩이 없으면 문자를 직접 적어 넣거나 이미지 입력을 켜세요.
- PNG, JPEG, BMP, 단일 페이지 TIFF를 지원합니다. 장당 최대 25 MiB, 2,500만 화소입니다. 미리보기의 긴 변은 최대 4,096px, 모델에 보낼 PNG는 최대 1,600px입니다. 주요 색상은 분석용 이미지 픽셀을 묶은 근삿값입니다. 같은 크기의 이미지는 첫 화면과 비교해 RGB 성분 중 하나라도 24 이상 바뀐 픽셀의 비율과 범위를 표시합니다. 스크롤이나 창 위치 변화도 차이로 잡힙니다.
- 프로젝트는 1,500개 파일, 합계 16 MiB, 파일당 512 KiB 및 3만 줄로 제한합니다. [지원 형식과 제외 규칙](SourceLoader.cs)을 참고하세요. 숨김 항목, 연결 경로, 주요 빌드 폴더와 일부 자격 증명 파일명은 제외합니다. .gitignore의 일반적인 경로 패턴을 지원합니다. 모든 비밀값을 찾지는 못하므로 첨부 전에 대상 폴더를 확인하세요.
- 원본 소스와 이미지를 대화 DB에 별도 저장하지 않습니다. 파일명과 인용 위치, 모델이 읽어서 답한 내용은 기록에 남을 수 있습니다. 첨부를 해제하거나 대화를 바꾸면 해당 원문을 다음 질문에 사용하지 않습니다.

### 대화

- Enter로 전송하고 Shift+Enter로 줄을 바꿉니다. **다시 생성**은 새 메시지를 추가합니다. 일반 대화에서는 로컬 서버가 대화 템플릿을 적용한 뒤 토큰 수를 계산합니다. 최대 출력 2,048토큰과 안전 여유를 남기고, 이전 질문과 답변은 한 쌍씩 제외합니다. 이미지 입력에는 별도 여유를 둡니다.
- 모델이 출력 한도에 도달하거나 응답이 중단되면 남은 내용을 보관할지 선택할 수 있습니다. 미완성 답변, 인용 번호에 문제가 있는 답변, 완료 여부를 알 수 없는 0.1 기록은 계속 읽고 복사할 수 있습니다. 다음 질문의 자동 문맥과 파일 변경에는 사용하지 않습니다.
- 같은 대화를 여러 창에서 수정하면 먼저 저장한 변경을 유지합니다. 저장 충돌이 발생한 창은 임시 대화로 전환합니다. 창을 닫거나 다른 대화로 바꾸기 전에 **대화 내보내기**로 보관하세요. 다른 창에서 삭제한 기록은 자동으로 다시 만들지 않습니다. 손상된 기록은 DB에 남겨 두고 읽을 수 있는 대화만 표시합니다. 이전 버전과 동시에 실행하지 마세요.
- 일반 대화는 %LOCALAPPDATA%\MyMuse\history.db에 현재 Windows 계정의 DPAPI로 암호화해 저장합니다. 임시 대화는 DB에 남기지 않습니다. 내보낸 Markdown과 소스 백업은 평문입니다. 엔진은 127.0.0.1 임시 포트와 세션 키를 사용합니다.

### 문서

- 텍스트 PDF, DOCX, XLSX, UTF-8 TXT와 Markdown을 지원합니다. 문서는 한 번에 최대 100개, 합계 200MB, 추출 텍스트 4천만 자까지입니다. XLSX의 숨긴 시트, 행, 열은 건너뜁니다. 스캔 PDF의 문자 인식과 수식 재계산은 지원하지 않습니다.
- 일반 질문은 키워드와 SQLite FTS5로 문단을 찾고, 선택한 경우 다국어 E5를 CPU에서 실행합니다. 의미 검색은 전체 후보를 검사하므로 큰 자료에서는 오래 걸릴 수 있습니다. 관련도가 높은 최대 5개 조각을 문맥 길이에 맞게 사용합니다.
- **문서 요약**은 전체 추출 내용을 원문 순서로 처리합니다. 문맥보다 길면 구간별로 요약한 뒤 결과를 합칩니다. 중간 단계가 완료되지 않으면 안내하고 멈춥니다. 모델이 요약 과정에서 세부 사항을 생략할 수 있습니다.
- **입력창의 도구 아이콘 → 최근 분석 근거 확인**에서 검색 자료와 답변이 인용한 자료를 구분해 봅니다. 일치하는 번호는 위치 확인에만 쓰입니다. 인용문이 실제 주장을 뒷받침하는지 원문을 확인하세요. 원본이 수정되거나 삭제되면 다시 검색해야 합니다.
- 첨부한 자료는 개별 해제나 **비우기** 전까지 현재 대화에서 유지됩니다. 첨부한 요청은 현재 질문과 현재 자료만 사용합니다.

### 파일 변경과 복구

![실제 Windows 앱에서 삭제 행과 추가 행을 표시한 예제](output/review.png)

- 모델이 첫 번째 코드 블록 바로 위에 `src/api/orders.ts:12~12 [4]`처럼 실제 파일 경로, 교체할 줄 범위, 인용 번호를 명시하면 앱이 원문과 대조합니다. 일치하면 **변경안 검토**로 지정한 부분만 교체한 결과를 봅니다. 범위를 확인하지 못하면 편집기에서 교체할 영역을 직접 선택하고 **적용 위치 선택**을 누릅니다. 선택 영역이 없으면 프로젝트와 파일을 별도로 지정해 파일 전체 교체를 검토합니다.
- **도구 아이콘 → 파일 선택 후 변경안 검토**에서도 완료된 답변의 첫 코드 블록이나 일반 대화 본문을 검토합니다. 코드·이미지 분석에서는 코드 블록만 사용합니다. 미완성 답변과 닫히지 않은 코드 블록은 차단합니다. [허용된 확장자](Edit.cs)의 UTF-8 파일과 수정안은 각각 64KB 이하여야 하며 연결 경로를 허용하지 않습니다.
- 추가·삭제 줄과 경로를 확인하고 필요하면 **수정안 편집**으로 수정합니다. **백업 후 적용**에서 다시 확인해야 저장합니다. 기존 파일은 같은 폴더의 .bak으로 보존합니다. 적용 전후의 내용을 검증하고 실패 시 자동 복원을 시도합니다. 다른 변경이 감지되면 중단합니다. **도구 아이콘 → 마지막 변경 복원**은 현재 실행 중에 사용할 수 있습니다. 생성된 명령이나 코드는 실행하지 않습니다.
- **모델 및 설정**은 파일 검증과 모델 시작이 성공한 경우에만 저장합니다. 시작 실패 시 실행 중이던 모델을 다시 불러옵니다. 손상된 다운로드 임시 파일은 .bad로 따로 두며, 다시 시도하면 처음부터 받습니다.
- 업데이트 전 앱을 종료하세요. Install.ps1은 파일 해시와 새 버전의 오프라인 시작 검사를 통과한 뒤 시작 메뉴 바로가기를 교체합니다. 기존 설정, 대화 DB와 바로가기는 %LOCALAPPDATA%\MyMuse\backups 아래 버전별 폴더에 복사합니다. 이전 버전과 백업은 직접 관리하세요. 백업에도 삭제 전 대화가 남을 수 있습니다. ZIP을 직접 실행하는 경우 데이터 폴더를 먼저 별도로 백업하세요.
- 이전 버전으로 돌아갈 때는 앱 종료 후 현재 데이터를 별도로 보관하고 이전 실행 파일과 당시의 데이터 복사본을 함께 사용하세요. 제거하려면 바로가기와 설치 폴더를 지우고 기록, 백업과 모델 파일은 필요에 따라 정리하세요.

## 개발 및 검증

Windows x64와 .NET 10 SDK에서 저장소 루트 기준으로 실행합니다. `Run-MyMuse.cmd --verify-install`은 창을 띄우지 않고 소스 빌드와 시작 검사를 수행합니다. 마지막 두 줄의 배포 스크립트는 커밋 번호를 사용하므로 Git으로 복제한 저장소에서 실행합니다.

~~~powershell
dotnet build MyMuse.sln -c Release
dotnet restore MyMuse.csproj -r win-x64 --locked-mode
dotnet build MyMuse.csproj -c Release -r win-x64 --no-restore -p:AnalysisMode=Recommended -warnaserror
dotnet run --project tests/Smoke.csproj -c Release -r win-x64
dotnet run --project tests/Smoke.csproj -c Release -r win-x64 -- --ocr
dotnet run --project tests/Smoke.csproj -c Release -r win-x64 -- .local
.\package.ps1
.\tests\InstallTests.ps1 -Package ".\dist\MyMuse-$(git rev-parse --short HEAD)"
~~~

--ocr 옵션은 16~32px 크기의 밝은 배경과 어두운 배경에 한글·영문 문구 20개를 그려 Windows OCR 결과와 비교합니다. 공백과 대소문자를 무시하며, 이 시험으로 실제 화면이나 생성형 모델의 정확도를 추정할 수 없습니다.

기본 검사는 외부 모델 없이 WPF 혼합 첨부와 전송, 소스 탐색, 분할 검토, 선택 영역과 픽셀 비교, 보관 선택, 스트리밍 종료 상태, 대화 동시 저장, 문서 검색, 파일 복원, 설정 복구를 시험합니다. GitHub Actions에서 main 푸시와 PR마다 실행합니다.

.local 인수는 선택 사항입니다. 두 엔진 ZIP과 작은 시험용 test.gguf를 준비하면 실제 로컬 서버의 토큰 계산, 잘림 감지, 중지와 재요청을 검사합니다. model.onnx와 tokenizer.json도 있으면 E5 추론을 시험합니다. 추가로 .local/vision-test에 [SmolVLM-256M-Instruct-GGUF](https://huggingface.co/ggml-org/SmolVLM-256M-Instruct-GGUF/tree/b9e4379657e1450d04d02eec8e345667265b0a00)의 Q8_0 모델과 Q8_0 mmproj를 넣으면 해시 검사 후 단일·복수 이미지, 소스 혼합 요청과 일반 대화 복귀를 시험합니다. 소형 모델 시험은 요청 처리 여부를 확인합니다. 이미지 판독과 답변의 정확도는 별도 평가가 필요합니다.

패키지 스크립트는 현재 커밋 이름으로 자체 포함 ZIP을 만듭니다. 설치 시험은 .local 아래 별도 폴더에만 복사본과 시험용 바로가기를 만듭니다.

실제 30B 모델의 품질과 이미지 입력, 장시간 안정성, 정량적 검색 정확도, RTX 4000 Ada 20GB에서의 성능은 현장 검증이 남았습니다. 코드 서명과 자동 업데이트는 제공하지 않습니다.

## 주요 의존성과 출처

모델과 엔진은 Git에 포함하지 않습니다. 각 프로젝트의 라이선스와 사용 조건을 확인하세요.

- [Meta GGUF](https://huggingface.co/meta-models/Muse-Glimmer-1.5-30B-GGUF)와 [llama.cpp b13563](https://github.com/ggml-org/llama.cpp/releases/tag/b13563), [CUDA](https://docs.nvidia.com/cuda/eula/index.html)
- [다국어 E5](https://huggingface.co/intfloat/multilingual-e5-small), [ONNX Runtime](https://github.com/microsoft/onnxruntime), [Tokenizers.HuggingFace](https://www.nuget.org/packages/Tokenizers.HuggingFace)
- [AvalonEdit](https://www.nuget.org/packages/AvalonEdit), [DiffPlex](https://www.nuget.org/packages/DiffPlex)
- [Roslyn](https://github.com/dotnet/roslyn), [Windows OCR](https://learn.microsoft.com/uwp/api/windows.media.ocr.ocrengine)
- [PdfPig](https://github.com/UglyToad/PdfPig), [Open XML SDK](https://github.com/dotnet/Open-XML-SDK), [Microsoft.Data.Sqlite](https://www.nuget.org/packages/Microsoft.Data.Sqlite)
