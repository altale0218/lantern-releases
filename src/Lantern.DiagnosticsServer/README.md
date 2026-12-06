# Lantern 传输诊断后台

运行 `node src/Lantern.DiagnosticsServer/server.cjs`。在服务环境中设置 `LANTERN_DIAGNOSTICS_DIRECTORY` 为专用私有数据目录，并设置 `LANTERN_DIAGNOSTICS_ADMIN_TOKEN` 为至少 32 字符的随机令牌。服务只监听回环地址，默认端口 8097，可通过 `LANTERN_DIAGNOSTICS_PORT` 配置。

通过 HTTPS 反向代理转发 `POST /reports` 和 `GET /admin/reports`。为入口关闭包含请求来源地址、请求体或授权头的访问日志，为上传施加速率和请求大小限制，并保管管理员令牌。客户端只填写 HTTPS 上传地址，管理员令牌只由维护者保管。

管理员使用 `Authorization: Bearer <token>` 查看 `GET /admin/reports`。接口返回最近最多 50 条报告，支持 `?id=<报告编号>` 或 `?task=<传输任务编号>`。同一已建立的传输在收发两端共用任务编号。按方向和阶段查看错误类型、错误码以及中断时的已传字节数。报告来自客户端，分析时需要结合两端记录。

单份报告最多 64 条失败事件。服务只保存白名单内的字段，报告保存期为 14 天，在下一次访问时清理过期文件。目录上限为 1,000 份。共享给其他维护者前，请确认日志处理方式符合部署方的隐私说明。

客户端的入口在「设置 → 关于闪传 → 传输诊断」。填写以 `/reports` 结尾的 HTTPS 地址后即可上传。自动上传默认关闭，开启后由新的传输失败触发，客户端最多每 15 分钟尝试一次。用户也可预览并复制本机记录。
