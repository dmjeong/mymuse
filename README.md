# MyMuse

Meta Muse Glimmer 1.5 30B를 Windows PC에서 실행하는 한국어 데스크톱 앱입니다. WPF 화면과 로컬 llama.cpp 서버로 구성한 시험판입니다. [전체 개발 계획](DEVELOPMENT_PLAN.md)과 [릴리스](https://github.com/dmjeong/mymuse/releases)를 참고하세요.

![MyMuse 첫 화면](output/window.png)

## 시작하기

1. Windows 11 x64와 최신 NVIDIA 드라이버를 권장합니다. 목표 장비는 RTX 4000 Ada 20GB, RAM 32GB, 여유 디스크 25GB 이상입니다. 실제 장비에서 성능과 VRAM을 측정하기 전까지 지원을 보장하지 않습니다.
2. 릴리스 ZIP의 SHA-256을 확인하고 일반 사용자 폴더에 모두 풉니다. MyMuse.exe를 실행합니다. 시작 메뉴 바로가기가 필요하면 압축을 푼 폴더의 Install.ps1을 PowerShell에서 실행합니다. 관리자 권한은 필요 없습니다. 시험판에는 코드 서명이 없습니다.
3. **모델 및 설정**에서 충분한 공간이 있는 폴더를 선택하고 16384로 시작합니다. **누락 파일 다운로드 및 시작**을 누르면 Meta의 텍스트 GGUF 약 15.7GB와 Windows CUDA 12.4용 엔진 ZIP 두 개 약 0.8GB를 받습니다. 이미지 옵션은 약 1.66GB, 다국어 E5는 약 488MB가 추가됩니다. 다운로드 중 중지를 누르면 다음 시도에서 서버가 지원할 경우 이어받습니다.
4. 파일 검증 후 앱이 엔진을 시작합니다. 다음부터는 **모델 시작**만 누르거나 자동 시작을 켭니다. 메모리 부족 시 다른 GPU 앱을 닫고 8192로 낮춰 보세요. 검증에 실패한 파일은 별도 보관 후 다시 받으세요. 처음부터 오프라인 설치하려면 [고정된 파일명과 해시](Assets.cs)에 맞춰 GGUF와 원본 ZIP을 한 폴더에 복사하고 **로컬 파일 검증 및 시작**을 누르세요. E5는 onnx 하위의 두 파일을 같은 폴더 루트에 둡니다.

## 0.2.0 시험판 사용 안내

- Enter로 전송하고 Shift+Enter로 줄을 바꿉니다. **다시 생성**은 새 메시지를 추가합니다. 일반 대화에서는 로컬 서버가 대화 템플릿을 적용한 뒤 토큰 수를 계산합니다. 최대 출력 2,048토큰과 안전 여유를 남기고, 이전 질문과 답변은 한 쌍씩 제외합니다. 이미지 입력에는 별도 여유를 둡니다.
- 모델이 출력 한도에 도달하거나 응답이 중단되면 남은 내용을 보관할지 선택할 수 있습니다. 미완성 답변, 인용 번호에 문제가 있는 답변, 완료 여부를 알 수 없는 0.1 기록은 계속 읽고 복사할 수 있습니다. 다음 질문의 자동 문맥과 파일 변경에는 사용하지 않습니다.
- 같은 대화를 여러 창에서 수정하면 먼저 저장한 변경을 유지합니다. 저장 충돌이 발생한 창은 임시 대화로 전환합니다. 창을 닫거나 다른 대화로 바꾸기 전에 **대화 내보내기**로 보관하세요. 다른 창에서 삭제한 기록은 자동으로 다시 만들지 않습니다. 손상된 기록은 DB에 남겨 두고 읽을 수 있는 대화만 표시합니다. 이전 버전과 동시에 실행하지 마세요.
- 일반 대화는 %LOCALAPPDATA%\MyMuse\history.db에 현재 Windows 계정의 DPAPI로 암호화해 저장합니다. 임시 대화는 DB에 남기지 않습니다. 내보낸 Markdown과 소스 백업은 평문입니다. 엔진은 127.0.0.1 임시 포트와 세션 키를 사용합니다.

### 문서와 이미지

- 텍스트 PDF, DOCX, XLSX, UTF-8 TXT와 Markdown을 지원합니다. 문서는 한 번에 최대 100개, 합계 200MB, 추출 텍스트 4천만 자까지입니다. XLSX의 숨긴 시트, 행, 열은 건너뜁니다. OCR과 수식 재계산은 지원하지 않습니다.
- 일반 질문은 키워드와 SQLite FTS5로 문단을 찾고, 선택한 경우 다국어 E5를 CPU에서 실행합니다. 의미 검색은 전체 후보를 검사하므로 큰 자료에서는 오래 걸릴 수 있습니다. 관련도가 높은 최대 5개 조각을 문맥 길이에 맞게 사용합니다.
- **문서 요약**은 전체 추출 내용을 원문 순서로 처리합니다. 문맥보다 길면 구간별로 요약한 뒤 결과를 합칩니다. 중간 단계가 완료되지 않으면 안내하고 멈춥니다. 모델이 요약 과정에서 세부 사항을 생략할 수 있습니다.
- **작업 → 최근 검색 원문 및 인용 번호 확인**에서 검색 자료와 답변이 인용한 자료를 구분해 봅니다. 일치하는 번호는 위치 확인에만 쓰입니다. 인용문이 실제 주장을 뒷받침하는지 원문을 확인하세요. 원본이 수정되거나 삭제되면 다시 검색해야 합니다.
- 이미지 옵션을 켜면 PNG 또는 JPEG 한 장을 보낼 수 있습니다. 문서나 이미지는 교체하거나 **비우기**를 누를 때까지 유지됩니다. 첨부한 요청은 현재 질문과 현재 자료만 사용합니다. 비운 뒤에도 대화에 답변이 남지만 다음 질문에 그 답변을 전달하지 않습니다.

### 파일 변경과 복구

- **작업**에서 완료된 답변의 첫 코드 블록 또는 본문 전체를 검토합니다. 닫히지 않은 코드 블록이 있으면 변경을 차단합니다. 프로젝트 폴더와 그 안의 UTF-8 파일을 선택합니다. 원본과 변경안은 지정 확장자와 각각 64KB 이하로 제한합니다. 연결 경로를 허용하지 않습니다.
- 변경 구간과 양쪽 내용을 확인한 뒤 승인하면 파일 전체를 교체합니다. 기존 파일은 같은 폴더의 .bak으로 보관합니다. 변경 결과를 검증하고 실패 시 자동 복원을 시도합니다. 그 사이 다른 변경이 감지되면 덮어쓰지 않고 안내합니다. **마지막 변경 복원**은 현재 실행 중에 사용할 수 있습니다. 생성된 명령이나 코드를 실행하지 않습니다.
- **모델 및 설정**은 파일 검증과 모델 시작이 성공한 경우에만 저장합니다. 시작 실패 시 실행 중이던 모델을 다시 불러옵니다. 손상된 다운로드 임시 파일은 .bad로 따로 두며, 다시 시도하면 처음부터 받습니다.
- 업데이트 전 앱을 종료하세요. Install.ps1은 파일 해시와 새 버전의 오프라인 시작 검사를 통과한 뒤 시작 메뉴 바로가기를 교체합니다. 기존 설정, 대화 DB와 바로가기는 %LOCALAPPDATA%\MyMuse\backups 아래 버전별 폴더에 복사합니다. 이전 버전과 백업은 직접 관리하세요. 백업에도 삭제 전 대화가 남을 수 있습니다. ZIP을 직접 실행하는 경우 데이터 폴더를 먼저 별도로 백업하세요.
- 이전 버전으로 돌아갈 때는 앱 종료 후 현재 데이터를 별도로 보관하고 이전 실행 파일과 당시의 데이터 복사본을 함께 사용하세요. 제거하려면 바로가기와 설치 폴더를 지우고 기록, 백업과 모델 파일은 필요에 따라 정리하세요.

## 개발 및 검증

Windows x64와 .NET 10 SDK에서 저장소 루트 기준으로 실행합니다.

~~~powershell
dotnet restore MyMuse.csproj -r win-x64 --locked-mode
dotnet build MyMuse.csproj -c Release -r win-x64 --no-restore -p:AnalysisMode=Recommended -warnaserror
dotnet run --project tests/Smoke.csproj -c Release -r win-x64
dotnet run --project tests/Smoke.csproj -c Release -r win-x64 -- .local
.\package.ps1
.\tests\InstallTests.ps1 -Package ".\dist\MyMuse-$(git rev-parse --short HEAD)"
~~~

기본 검사는 외부 모델 없이 WPF 전송과 보관 선택, 스트리밍 종료 상태, 대화 동시 저장, 문서 검색, 파일 복원, 설정 복구를 시험합니다. GitHub Actions에서 main 푸시와 PR마다 실행합니다.

.local 인수는 선택 사항입니다. 두 엔진 ZIP과 작은 시험용 test.gguf를 준비하면 실제 로컬 서버의 토큰 계산, 잘림 감지, 중지와 재요청을 검사합니다. model.onnx와 tokenizer.json도 있으면 E5 추론을 시험합니다. 패키지 스크립트는 현재 커밋 이름으로 자체 포함 ZIP을 만듭니다. 설치 시험은 .local 아래 별도 폴더에만 복사본과 시험용 바로가기를 만듭니다.

실제 30B 모델의 품질과 이미지 입력, 장시간 안정성, 정량적 검색 정확도, RTX 4000 Ada 20GB에서의 성능은 현장 검증이 남았습니다. 코드 서명과 자동 업데이트는 제공하지 않습니다.

## 주요 의존성과 출처

모델과 엔진은 Git에 포함하지 않습니다. 각 프로젝트의 라이선스와 사용 조건을 확인하세요.

- [Meta GGUF](https://huggingface.co/meta-models/Muse-Glimmer-1.5-30B-GGUF)와 [llama.cpp b13563](https://github.com/ggml-org/llama.cpp/releases/tag/b13563), [CUDA](https://docs.nvidia.com/cuda/eula/index.html)
- [다국어 E5](https://huggingface.co/intfloat/multilingual-e5-small), [ONNX Runtime](https://github.com/microsoft/onnxruntime), [Tokenizers.HuggingFace](https://www.nuget.org/packages/Tokenizers.HuggingFace)
- [PdfPig](https://github.com/UglyToad/PdfPig), [Open XML SDK](https://github.com/dotnet/Open-XML-SDK), [Microsoft.Data.Sqlite](https://www.nuget.org/packages/Microsoft.Data.Sqlite)
