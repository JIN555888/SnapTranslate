# 사용한 오픈소스와 외부 서비스

SnapTranslate 는 아래 소프트웨어와 서비스를 사용합니다.

## 오픈소스

### .NET (런타임, Windows Forms)

- 출처: https://github.com/dotnet/runtime , https://github.com/dotnet/winforms
- 라이선스: MIT
- `-self-contained.zip` 배포본에는 .NET 런타임이 함께 들어 있습니다.
- .NET 자체가 포함하는 제3자 구성 요소 고지: https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT

### C#/WinRT (Windows SDK .NET 투영)

- 출처: https://github.com/microsoft/CsWinRT
- 라이선스: MIT
- Windows 내장 OCR 을 .NET 에서 호출하는 데 사용합니다.

위 두 항목의 라이선스 전문:

```
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors
Copyright (c) Microsoft Corporation.

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### ONNX Runtime

- 출처: https://github.com/microsoft/onnxruntime
- 라이선스: MIT — Copyright (c) Microsoft Corporation (전문은 위 MIT 라이선스와 같음)
- PaddleOCR 모델을 실행하는 데 사용합니다. 실행 파일에 포함됩니다.
- 제3자 구성 요소 고지: https://github.com/microsoft/onnxruntime/blob/main/ThirdPartyNotices.txt

### SkiaSharp

- 출처: https://github.com/mono/SkiaSharp
- 라이선스: MIT — Copyright (c) Microsoft Corporation (전문은 위 MIT 라이선스와 같음)
- 포함하는 Skia(Google, BSD-3-Clause) 등의 고지: https://github.com/mono/SkiaSharp/blob/main/THIRD-PARTY-NOTICES.txt

### RapidOcrNet

- 출처: https://github.com/BobLd/RapidOcrNet (BobLd, RapidOCR)
- 라이선스: Apache License 2.0 — https://www.apache.org/licenses/LICENSE-2.0
- PaddleOCR 모델로 글자 위치를 찾고 읽는 데 사용합니다. 실행 파일에 포함됩니다.

### Clipper2

- 출처: https://github.com/AngusJohnson/Clipper2 (Angus Johnson)
- 라이선스: Boost Software License 1.0 — https://www.boost.org/LICENSE_1_0.txt

### PaddleOCR 모델 (PP-OCRv6, PP-OCRv5)

- 출처: https://github.com/PaddlePaddle/PaddleOCR , ONNX 변환본: https://www.modelscope.cn/models/RapidAI/RapidOCR
- 라이선스: Apache License 2.0
- 프로그램에 포함해 배포하지 않습니다. 사용자가 설정에서 `모델 내려받기` 를 누르면 위 주소에서 받습니다.

RapidOcrNet 과 PaddleOCR 모델의 Apache License 2.0 전문:

```

                                 Apache License
                           Version 2.0, January 2004
                        http://www.apache.org/licenses/

   TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION

   1. Definitions.

      "License" shall mean the terms and conditions for use, reproduction,
      and distribution as defined by Sections 1 through 9 of this document.

      "Licensor" shall mean the copyright owner or entity authorized by
      the copyright owner that is granting the License.

      "Legal Entity" shall mean the union of the acting entity and all
      other entities that control, are controlled by, or are under common
      control with that entity. For the purposes of this definition,
      "control" means (i) the power, direct or indirect, to cause the
      direction or management of such entity, whether by contract or
      otherwise, or (ii) ownership of fifty percent (50%) or more of the
      outstanding shares, or (iii) beneficial ownership of such entity.

      "You" (or "Your") shall mean an individual or Legal Entity
      exercising permissions granted by this License.

      "Source" form shall mean the preferred form for making modifications,
      including but not limited to software source code, documentation
      source, and configuration files.

      "Object" form shall mean any form resulting from mechanical
      transformation or translation of a Source form, including but
      not limited to compiled object code, generated documentation,
      and conversions to other media types.

      "Work" shall mean the work of authorship, whether in Source or
      Object form, made available under the License, as indicated by a
      copyright notice that is included in or attached to the work
      (an example is provided in the Appendix below).

      "Derivative Works" shall mean any work, whether in Source or Object
      form, that is based on (or derived from) the Work and for which the
      editorial revisions, annotations, elaborations, or other modifications
      represent, as a whole, an original work of authorship. For the purposes
      of this License, Derivative Works shall not include works that remain
      separable from, or merely link (or bind by name) to the interfaces of,
      the Work and Derivative Works thereof.

      "Contribution" shall mean any work of authorship, including
      the original version of the Work and any modifications or additions
      to that Work or Derivative Works thereof, that is intentionally
      submitted to Licensor for inclusion in the Work by the copyright owner
      or by an individual or Legal Entity authorized to submit on behalf of
      the copyright owner. For the purposes of this definition, "submitted"
      means any form of electronic, verbal, or written communication sent
      to the Licensor or its representatives, including but not limited to
      communication on electronic mailing lists, source code control systems,
      and issue tracking systems that are managed by, or on behalf of, the
      Licensor for the purpose of discussing and improving the Work, but
      excluding communication that is conspicuously marked or otherwise
      designated in writing by the copyright owner as "Not a Contribution."

      "Contributor" shall mean Licensor and any individual or Legal Entity
      on behalf of whom a Contribution has been received by Licensor and
      subsequently incorporated within the Work.

   2. Grant of Copyright License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      copyright license to reproduce, prepare Derivative Works of,
      publicly display, publicly perform, sublicense, and distribute the
      Work and such Derivative Works in Source or Object form.

   3. Grant of Patent License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      (except as stated in this section) patent license to make, have made,
      use, offer to sell, sell, import, and otherwise transfer the Work,
      where such license applies only to those patent claims licensable
      by such Contributor that are necessarily infringed by their
      Contribution(s) alone or by combination of their Contribution(s)
      with the Work to which such Contribution(s) was submitted. If You
      institute patent litigation against any entity (including a
      cross-claim or counterclaim in a lawsuit) alleging that the Work
      or a Contribution incorporated within the Work constitutes direct
      or contributory patent infringement, then any patent licenses
      granted to You under this License for that Work shall terminate
      as of the date such litigation is filed.

   4. Redistribution. You may reproduce and distribute copies of the
      Work or Derivative Works thereof in any medium, with or without
      modifications, and in Source or Object form, provided that You
      meet the following conditions:

      (a) You must give any other recipients of the Work or
          Derivative Works a copy of this License; and

      (b) You must cause any modified files to carry prominent notices
          stating that You changed the files; and

      (c) You must retain, in the Source form of any Derivative Works
          that You distribute, all copyright, patent, trademark, and
          attribution notices from the Source form of the Work,
          excluding those notices that do not pertain to any part of
          the Derivative Works; and

      (d) If the Work includes a "NOTICE" text file as part of its
          distribution, then any Derivative Works that You distribute must
          include a readable copy of the attribution notices contained
          within such NOTICE file, excluding those notices that do not
          pertain to any part of the Derivative Works, in at least one
          of the following places: within a NOTICE text file distributed
          as part of the Derivative Works; within the Source form or
          documentation, if provided along with the Derivative Works; or,
          within a display generated by the Derivative Works, if and
          wherever such third-party notices normally appear. The contents
          of the NOTICE file are for informational purposes only and
          do not modify the License. You may add Your own attribution
          notices within Derivative Works that You distribute, alongside
          or as an addendum to the NOTICE text from the Work, provided
          that such additional attribution notices cannot be construed
          as modifying the License.

      You may add Your own copyright statement to Your modifications and
      may provide additional or different license terms and conditions
      for use, reproduction, or distribution of Your modifications, or
      for any such Derivative Works as a whole, provided Your use,
      reproduction, and distribution of the Work otherwise complies with
      the conditions stated in this License.

   5. Submission of Contributions. Unless You explicitly state otherwise,
      any Contribution intentionally submitted for inclusion in the Work
      by You to the Licensor shall be under the terms and conditions of
      this License, without any additional terms or conditions.
      Notwithstanding the above, nothing herein shall supersede or modify
      the terms of any separate license agreement you may have executed
      with Licensor regarding such Contributions.

   6. Trademarks. This License does not grant permission to use the trade
      names, trademarks, service marks, or product names of the Licensor,
      except as required for reasonable and customary use in describing the
      origin of the Work and reproducing the content of the NOTICE file.

   7. Disclaimer of Warranty. Unless required by applicable law or
      agreed to in writing, Licensor provides the Work (and each
      Contributor provides its Contributions) on an "AS IS" BASIS,
      WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or
      implied, including, without limitation, any warranties or conditions
      of TITLE, NON-INFRINGEMENT, MERCHANTABILITY, or FITNESS FOR A
      PARTICULAR PURPOSE. You are solely responsible for determining the
      appropriateness of using or redistributing the Work and assume any
      risks associated with Your exercise of permissions under this License.

   8. Limitation of Liability. In no event and under no legal theory,
      whether in tort (including negligence), contract, or otherwise,
      unless required by applicable law (such as deliberate and grossly
      negligent acts) or agreed to in writing, shall any Contributor be
      liable to You for damages, including any direct, indirect, special,
      incidental, or consequential damages of any character arising as a
      result of this License or out of the use or inability to use the
      Work (including but not limited to damages for loss of goodwill,
      work stoppage, computer failure or malfunction, or any and all
      other commercial damages or losses), even if such Contributor
      has been advised of the possibility of such damages.

   9. Accepting Warranty or Additional Liability. While redistributing
      the Work or Derivative Works thereof, You may choose to offer,
      and charge a fee for, acceptance of support, warranty, indemnity,
      or other liability obligations and/or rights consistent with this
      License. However, in accepting such obligations, You may act only
      on Your own behalf and on Your sole responsibility, not on behalf
      of any other Contributor, and only if You agree to indemnify,
      defend, and hold each Contributor harmless for any liability
      incurred by, or claims asserted against, such Contributor by reason
      of your accepting any such warranty or additional liability.

   END OF TERMS AND CONDITIONS
```

## 외부 서비스·운영체제 기능

### 글자 인식 — Windows 내장 OCR

- Windows 에 들어 있는 기능(`Windows.Media.Ocr`)을 호출합니다. 프로그램에 포함해 배포하지 않습니다.
- Windows 는 Microsoft Corporation 의 상표입니다.

### 번역 — Google 번역

- 번역 결과는 Google 번역 서비스가 만든 것입니다.
- SnapTranslate 는 Google 과 제휴·보증 관계가 없는 개인 제작 프로그램입니다.
- 공식 유료 API 가 아닌 웹 번역 주소를 사용하므로, Google 의 정책에 따라 예고 없이 제한되거나 막힐 수 있습니다.
- Google 및 Google 번역은 Google LLC 의 상표입니다.

### 번역 — MyMemory

- Translated 사의 공개 번역 API(`api.mymemory.translated.net`)를 키 없이 사용합니다. 하루 무료 사용량(약 5,000자)이 있습니다.
- 번역 결과는 MyMemory 서비스가 만든 것입니다. SnapTranslate 는 Translated 와 제휴·보증 관계가 없습니다.

### 번역 — Gemini API

- 사용자가 직접 발급받아 입력한 API 키로 Google 의 Gemini API 를 호출합니다. 키는 사용자 PC 의 `config.json` 에만 저장됩니다.
- 사용량·요금·데이터 처리는 사용자의 Google 계정과 Gemini API 약관을 따릅니다.
- Gemini 는 Google LLC 의 상표입니다.

### 글자 인식 — Gemini API (선택)

- 설정 → 글자 인식 → `인식 엔진` 을 Gemini 로 고른 경우에만, 번역과 같은 API 키로 캡처한 화면 그림을 Gemini API 에 보내 글자를 읽습니다.

## 글꼴

- 아이콘의 글자 "가"와 화면 기본 글꼴은 Windows 에 설치된 "맑은 고딕"(Microsoft)으로 그렸습니다. 글꼴 파일은 포함해 배포하지 않습니다.
