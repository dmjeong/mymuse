# MyMuse

Meta Muse Glimmer 1.5 30B를 Windows PC에서 실행하는 한국어 데스크톱 앱입니다. WPF 화면과 로컬 llama.cpp 서버로 구성한 시험판입니다. [전체 개발 계획](DEVELOPMENT_PLAN.md)과 [릴리스](https://github.com/dmjeong/mymuse/releases)를 참고하세요.

![MyMuse 첫 화면](output/window.png)

## 시작하기

1. Windows 11 x64와 최신 NVIDIA 드라이버를 권장합니다. 목표 장비는 RTX 4000 Ada 20GB, RAM 32GB, 여유 디스크 25GB 이상입니다. 실제 장비에서 성능과 VRAM을 측정하기 전까지 지원을 보장하지 않습니다.
2. 릴리스 ZIP의 SHA-256을 확인하고 일반 사용자 폴더에 모두 풉니다. MyMuse.exe를 실행합니다. 시작 메뉴 바로가기가 필요하면 압축을 푼 폴더의 Install.ps1을 PowerShell에서 실행합니다. 관리자 권한은 필요 없습니다. 시험판에는 코드 서명이 없습니다.
3. **모델 및 설정**에서 충분한 공간이 있는 폴더를 선택하고 16384로 시작합니다. **저장 후 누락 파일 다운로드 및 시작**을 누르면 Meta의 텍스트 GGUF 약 15.7GB와 Windows CUDA 12.4용 엔진 ZIP 두 개 약 0.8GB를 받습니다. 이미지 옵션은 약 1.66GB, 다국어 E5는 약 488MB가 추가됩니다. 다운로드 중 중지를 누르면 다음 시도에서 서버가 지원할 경우 이어받습니다.
4. 파일 검증 후 앱이 엔진을 시작합니다. 다음부터는 **모델 시작**만 누르거나 자동 시작을 켭니다. 메모리 부족 시 다른 GPU 앱을 닫고 8192로 낮춰 보세요. 검증에 실패한 파일은 별도 보관 후 다시 받으세요. 처음부터 오프라인 설치하려면 [고정된 파일명과 해시](Assets.cs)에 맞춰 GGUF와 원본 ZIP을 한 폴더에 복사하고 설정 저장 후 모델을 시작하세요. E5는 onnx 하위의 두 파일을 같은 폴더 루트에 둡니다.

## 이용 범위

- Enter 전송, Shift+Enter 줄바꿈, 중지, 재요청, 대화 제목 편집과 삭제, Markdown 내보내기, 임시 대화를 지원합니다. 재요청은 새 메시지를 추가합니다. 오래된 문맥은 UTF-8 크기로 보수적으로 제한합니다.
- 문서 버튼에서 텍스트 PDF, DOCX, XLSX, UTF-8 TXT 및 MD를 고릅니다. 선택 범위에서 요청마다 검색합니다. SQLite FTS5와 짧은 단어 검색을 조합하고 E5 옵션은 최대 64개 후보를 CPU에서 다시 정렬합니다. 최대 5개 조각만 답변에 사용하므로 전체 문서 요약은 일부가 빠질 수 있습니다. 작업 메뉴에서 최근 검색 원문을 확인하세요. OCR과 수식 재계산은 지원하지 않습니다.
- 이미지 옵션을 켜고 재시작하면 PNG 또는 JPEG 한 장을 보낼 수 있습니다. 문서와 이미지는 교체되며 비우기 전까지 다음 요청에도 첨부됩니다. 앱을 닫으면 첨부 상태가 초기화됩니다.
- 작업 메뉴는 코드 복사, UTF-8 파일 전체 교체와 마지막 변경 복원, 메모장 실행, 진단 정보 확인을 지원합니다. 오른쪽 내용을 반드시 검토하세요. 기존 파일은 64KB 이하, 지정 확장자만 허용합니다. 승인 후 백업은 원본 옆에 남습니다. 임의 명령 실행은 지원하지 않습니다.
- 일반 기록은 %LOCALAPPDATA%\MyMuse\history.db에서 현재 계정 DPAPI로 보호합니다. 내보낸 파일과 .bak 백업은 평문입니다. 모델에 보낸 자료의 일부가 답변에 남을 수 있습니다. 임시 대화는 DB에 저장하지 않습니다. 엔진은 127.0.0.1 임시 포트와 세션 키를 사용합니다. 신뢰하는 파일과 사용자 계정에서만 이용하세요.
- 새 버전은 앱 종료 후 기록 폴더를 백업하고 새 ZIP을 다른 폴더에 풉니다. 이전 버전으로 복구하려면 이전 실행 파일과 해당 시점의 백업을 함께 사용하세요. 제거 시 바로가기와 설치 폴더를 지우고 모델 및 기록 폴더는 필요에 따라 별도로 관리하세요.

## 개발 및 검증

Windows x64와 .NET 10 SDK에서 저장소 루트 기준으로 실행합니다.

~~~powershell
dotnet build MyMuse.csproj -c Release -r win-x64
dotnet run --project tests/Smoke.csproj
dotnet run --project tests/Smoke.csproj -- .local
.\package.ps1
~~~

세 번째 명령은 선택 사항입니다. .local에 두 엔진 ZIP과 작은 테스트 전용 test.gguf를 준비합니다. model.onnx와 tokenizer.json이 있으면 E5 시험도 실행합니다. 테스트는 임시 폴더에서 실행합니다. 패키지 스크립트는 현재 커밋 이름의 자체 포함 ZIP을 dist에 만듭니다.

현재 확인한 것은 Windows 빌드, 테스트 문서 5종, 한국어 검색, E5 추론, 암호화 저장 및 삭제, 파일 복원과 충돌 방지, 소형 테스트 모델로 실행한 서버 인증 및 스트리밍입니다. 실제 30B와 이미지 입력, 장시간 사용, 정량적 검색 품질, RTX 4000 Ada 성능은 계획서의 현장 검증 대상으로 남습니다. 설치 및 이전 버전 복원은 수동 방식입니다. 배포 키 서명과 자동 업데이트, 자동 복원, 문서 위치를 원본 앱에서 바로 여는 기능은 미구현입니다.

## 주요 의존성과 출처

모델과 엔진은 Git에 포함하지 않습니다. 각 프로젝트의 라이선스와 사용 조건을 확인하세요.

- [Meta GGUF](https://huggingface.co/meta-models/Muse-Glimmer-1.5-30B-GGUF)와 [llama.cpp b13563](https://github.com/ggml-org/llama.cpp/releases/tag/b13563), [CUDA](https://docs.nvidia.com/cuda/eula/index.html)
- [다국어 E5](https://huggingface.co/intfloat/multilingual-e5-small), [ONNX Runtime](https://github.com/microsoft/onnxruntime), [Tokenizers.HuggingFace](https://www.nuget.org/packages/Tokenizers.HuggingFace)
- [PdfPig](https://github.com/UglyToad/PdfPig), [Open XML SDK](https://github.com/dotnet/Open-XML-SDK), [Microsoft.Data.Sqlite](https://www.nuget.org/packages/Microsoft.Data.Sqlite)

