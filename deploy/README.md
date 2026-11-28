# Linux + PostgreSQL 部署

## 打包（开发机）

```powershell
powershell -ExecutionPolicy Bypass -File deploy/publish-linux.ps1
```

产物：`artifacts/fyserver-linux-x64.tar.gz`（自包含、非 AOT，服务器无需安装 .NET）。

## 服务器准备（Debian / Ubuntu）

```bash
sudo apt-get update && sudo apt-get install -y postgresql libicu-dev
sudo -u postgres createuser --pwprompt fyserver
sudo -u postgres createdb --owner fyserver fyserver
```

## 安装与升级

```bash
mkdir fyserver-pkg && tar -xzf fyserver-linux-x64.tar.gz -C fyserver-pkg
sudo bash fyserver-pkg/install.sh
journalctl -u fyserver -f
```

升级时重复同样步骤。服务器上的 `setting.json`、`config/`、`data/` 与后台上传的图片会保留。

## 首次初始化（开放公网端口之前完成）

在开发机建立 SSH 隧道：

```bash
ssh -L 1145:127.0.0.1:1145 <user>@<server>
```

浏览器打开 `http://127.0.0.1:1145/admin-ui/login.html`，先选择 PostgreSQL
（主机 `127.0.0.1`、端口 `5432`；本机连接且数据库未启用 SSL 时关闭“要求 SSL”），再创建 Owner 账号。

之后修改 `/opt/fyserver/setting.json` 的对外地址并 `sudo systemctl restart fyserver`，最后放行端口。
直接暴露端口时保持 `listenIp` 为 `0.0.0.0`；使用 `nginx.conf.example` 反向代理时改为 `127.0.0.1`。
没有 TLS 时后台密码是明文传输的，公网环境请只通过 HTTPS 或 SSH 隧道访问后台。

## 备份

需要同时备份数据库与 `/opt/fyserver/data/`、`/opt/fyserver/config/`、`/opt/fyserver/setting.json`。
`data/user-database.key` 用于解密数据库密码，`data/player-token.key` 用于校验玩家令牌。

```bash
sudo -u postgres pg_dump -Fc fyserver > fyserver.dump
```
