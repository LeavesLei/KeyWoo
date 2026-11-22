# Mac 正式签名与公证

本页用于维护 KeyWoo 的发布流程。当前已发布的 v1.0.5 仍使用本机签名；完成下列账号、证书和实包验证后，才能发布带 Apple 正式签名与公证的更新。

## 先完成 Apple 账号

使用自己的 Apple 账号加入个人 Apple Developer Program，开启双重认证，完成身份验证、协议确认和缴费。官方年费为 99 美元，实际以当地注册页为准。会员生效后，记录账号页面的 **Team ID**。[注册入口](https://developer.apple.com/programs/enroll/)

账号登录、双重认证、身份材料和付款由账号本人操作。

## 创建 Developer ID Application 证书

1. 在这台 Mac 打开「钥匙串访问」，选择「证书助理 → 从证书颁发机构请求证书」，填写账号邮箱和真实姓名，将 CSR 保存到磁盘。这一步会在本机生成对应私钥。
2. 登录 Apple Developer 的「Certificates, Identifiers & Profiles」，创建 **Developer ID Application**，上传刚才的 CSR。
3. 下载 `.cer` 并双击导入生成 CSR 的同一台 Mac。在钥匙串「我的证书」中确认它下面有对应的私钥。
4. 运行 `security find-identity -v -p codesigning`，找到 `Developer ID Application` 对应的 40 位 SHA-1 指纹。
5. 将该证书及私钥导出为设置了密码的 `.p12`，用于 GitHub 托管构建机的临时钥匙串。

当前 APP 和 DMG 使用 Developer ID Application。创建证书需要开发者团队的 Account Holder 操作。[Apple 证书说明](https://developer.apple.com/help/account/certificates/create-developer-id-certificates/)

## 创建公证凭据

在 App Store Connect 打开「Users and Access → Integrations → App Store Connect API」，由 Account Holder 开通 API 访问，再创建 **Team Key**，记录 **Key ID** 和 **Issuer ID**，下载一次性的 `AuthKey_….p8` 文件。使用支持公证的团队密钥。[Apple API 说明](https://developer.apple.com/documentation/appstoreconnectapi/creating-api-keys-for-app-store-connect-api)

证书和密钥文件在本机安全保存。向协作者提供 Team ID、证书指纹、Key ID 和 Issuer ID 即可；私钥内容、导出密码和账号验证码应直接配置到钥匙串或 GitHub Secrets。

## 配置 GitHub

打开 [KeyWoo 的 release-signing 环境](https://github.com/LeavesLei/KeyWoo/settings/environments)，选择 `release-signing`。该环境仅允许 `main` 分支使用。

Environment variables 中添加：

| 名称 | 内容 |
| --- | --- |
| `KEYWOO_APPLE_TEAM_ID` | 10 位 Team ID |
| `KEYWOO_DEVELOPER_ID_SHA1` | Developer ID Application 证书的完整 40 位 SHA-1 |
| `KEYWOO_NOTARY_KEY_ID` | 公证 Team API Key 的 Key ID |
| `KEYWOO_NOTARY_ISSUER_ID` | 该密钥的 Issuer ID |

Environment secrets 中添加：

| 名称 | 内容 |
| --- | --- |
| `KEYWOO_DEVELOPER_ID_P12_BASE64` | `.p12` 文件的 Base64 内容 |
| `KEYWOO_DEVELOPER_ID_P12_PASSWORD` | 导出 `.p12` 时设置的密码 |
| `KEYWOO_NOTARY_KEY_BASE64` | `.p8` 文件的 Base64 内容 |

可以在本机用 GitHub CLI 直接上传文件内容，避免将编码后的密钥粘贴到聊天或保存到仓库：

```sh
base64 < /absolute/path/DeveloperID.p12 | /opt/homebrew/bin/gh secret set KEYWOO_DEVELOPER_ID_P12_BASE64 --env release-signing --repo LeavesLei/KeyWoo
base64 < /absolute/path/AuthKey.p8 | /opt/homebrew/bin/gh secret set KEYWOO_NOTARY_KEY_BASE64 --env release-signing --repo LeavesLei/KeyWoo
```

其余 secret 可通过 GitHub 页面填写。所有私钥仅在构建机的临时目录和临时钥匙串使用，作业结束时清理。

## 构建并验证

在 GitHub Actions 手动运行 **macOS signed distribution**，选择 `main`。工作流会执行回归测试、Developer ID 签名、Apple 公证和安装包回读校验，生成可下载的验证记录与安装包。

正式模式需要同时通过以下检查：

- 证书由 Apple 信任链签发，团队和证书指纹与配置一致。
- 应用启用 Hardened Runtime，并具有安全时间戳。
- 应用与 DMG 的公证状态均为 `Accepted`，票据已附加并验证。
- ZIP 和 DMG 中的最终应用与清单一致，解包后的应用保留公证票据。
- Gatekeeper 接受应用和 DMG。

首次从本机自签名迁移到 Developer ID 时，macOS 可能要求重新授予输入监控和辅助功能权限。使用现有 Apple 芯片发布目标，安装包要求 macOS 14 或更新。[Apple 分发与公证说明](https://developer.apple.com/developer-id/)

## 本机构建

在证书已导入本机钥匙串后，设置公开标识并检查证书：

```sh
export KEYWOO_SIGNING_MODE=developer-id
export KEYWOO_APPLE_TEAM_ID=YOURTEAMID
export KEYWOO_DEVELOPER_ID_SHA1=YOUR_40_CHARACTER_CERTIFICATE_SHA1
python3 scripts/sign-app.py --check
```

公证可使用已存入钥匙串的 `KEYWOO_NOTARY_KEYCHAIN_PROFILE`，或设置 `KEYWOO_NOTARY_KEY_PATH`、`KEYWOO_NOTARY_KEY_ID`、`KEYWOO_NOTARY_ISSUER_ID`。`.p8` 文件权限需为 `0600`。

```sh
./scripts/build-app.sh release
python3 scripts/package-macos.py --app dist/KeyWoo.app --output dist/signed-release --require-trusted-distribution
```

首次替换本机自签名构建时，在这一次构建命令前加上 `KEYWOO_ALLOW_IDENTITY_MIGRATION=1`。后续使用同一正式证书的构建可直接运行上述命令。

Mac 和 Windows 安装包汇总发布时，可在 Mac 上运行 `python3 scripts/verify-release.py <安装包目录> --version <版本> --require-macos-notarization`，再次检查下载包中的签名、票据和 Gatekeeper 结果。

证书缺失、签名不可信或公证未获接受时，正式构建会报错，诊断报告在对应作业的验证附件中。

Windows 签名方案待确定。当前 Windows 发布包继续按其清单标记为未签名。
