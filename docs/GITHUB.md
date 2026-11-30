# GitHub에 올리는 방법 (초보자용)

준비물은 ZIP 두 개입니다.

| 파일 | 어디에 |
| --- | --- |
| `fx-widget-source.zip` | 저장소에 올릴 소스 (압축을 풀어서 올림) |
| `FX-Widget.zip` | 릴리스에 첨부할 실행 파일 (압축 그대로 첨부) |

## 1. 저장소 만들기

1. GitHub 오른쪽 위 **+ → New repository**를 누릅니다.
2. **Repository name**에 `fx-widget`을 입력합니다.
3. **Public**을 고릅니다.
4. **Add a README file**, **.gitignore**, **license**는 모두 **체크하지 않습니다**. (이미 들어 있어서 겹칩니다)
5. **Create repository**를 누릅니다.

## 2. 파일 올리기

1. 만든 저장소 화면에서 **uploading an existing file** 링크(또는 **Add file → Upload files**)를 누릅니다.
2. `fx-widget-source.zip`을 푼 폴더를 열고, **안에 있는 파일과 폴더를 모두 선택해서** 끌어다 놓습니다. `.github` 폴더도 같이 들어가야 자동 빌드가 됩니다.
3. 아래 **Commit changes**를 누릅니다.

## 3. 소개 문구 넣기

저장소 오른쪽 **About** 옆 톱니바퀴를 누르고 아래를 붙여 넣습니다.

- Description: `업무 중 환율 확인이 잦은데 쓸 만한 위젯이 없어서 만든 Windows 바탕화면 환율 위젯. 하나은행 USD·EUR·JPY·CNY, 은행 7곳 비교, 환산 계산기, 등락 그래프, 사진 배경.`
- Topics: `windows` `desktop-widget` `exchange-rate` `usd-krw` `wpf` `korea`

## 4. 첫 릴리스 v1.0.0 만들기

1. 저장소 오른쪽 **Releases → Create a new release**를 누릅니다.
2. **Choose a tag**에 `v1.0.0`을 입력하고 **Create new tag**를 누릅니다.
3. 제목에 `환율 위젯 v1.0.0`, 설명에 [RELEASE_NOTES.md](RELEASE_NOTES.md) 내용을 붙여 넣습니다.
4. 아래 첨부 칸에 `FX-Widget.zip`을 끌어다 놓고 **Publish release**를 누릅니다.

첨부를 깜빡해도 괜찮습니다. 1~2분 뒤 GitHub Actions가 자동으로 빌드해서 `FX-Widget.zip`을 붙여 줍니다.

## 게시 이미지와 본문

블로그나 커뮤니티에 올릴 때는 [게시용 본문](POST.md)과 [예시 이미지](images)를 쓰세요.
