# 验证清单

## 2.1.0 发布前检查

在 Windows 11 x64、简体中文、200% 缩放的交互式桌面上运行 `build.ps1`。下列结果区分真实系统接口与模拟操作。

| 范围 | 检查方法 | 结果 |
| --- | --- | --- |
| 离席控制器 | 18 个隔离场景。模拟双屏、误触、重复操作、锁屏重试、相机失败、验证取消与迟到回调等 | 通过 |
| 逻辑与窗口 | 61 项断言，包括遮罩手势处理、信号隔离、倒计时、设备选择、路径与隐藏窗口布局 | 通过 |
| 本地档案 | 实际调用当前用户 DPAPI，临时测试数据覆盖中文路径、区域格式、并发、损坏、清理边界和无照片场次 | 通过 |
| 编码 | 1920 × 1080 合成位图编码、解码与取消 | 通过 |
| 部署 | 解压到带空格及中文的目录，读取程序版本，验证状态码、文件清单与摘要 | 通过 |

测试不对实际用户拍照，不调起 Windows Hello 提示，不锁定测试电脑。离屏图使用程序控件生成，不包含真实人像或私人档案。当前结果不能保证所有摄像头、Windows Hello 设备、自动化工具和多屏组合都表现一致。

## 换电脑后的手动检查

先保存工作并确认可以解锁 Windows。不要在无人值守或执行重要任务时做首次测试。

- 初次打开应用，拍照、标题记录和单次输入锁屏应关闭。
- 按「我离开了」，核对每块显示器。移动鼠标不应报警。
- 点击「我是机主」并取消验证，确认遮罩仍在。再次验证成功后查看报告。未配置 Hello 时，用 Win + L 后正常解锁。
- 在确认可锁屏后，点击一次空白处并等待 10 秒，检查是否恢复遮罩。再次点击，在警告出现 3 秒后继续操作，检查系统是否锁屏。
- 可选拍照检查只在有许可、本人单独入镜时进行。确认页面有告知，并验证关闭功能时不会保存图片。
- 确认记录可查看、删除且不会写到程序目录。记录使用当前 Windows 账户保护，换机只迁移发行包。

## Windows 接口参考

- [桌面应用调用 Windows Hello](https://learn.microsoft.com/en-us/windows/win32/api/userconsentverifierinterop/nf-userconsentverifierinterop-iuserconsentverifierinterop-requestverificationforwindowasync)
- [亮屏及系统运行请求](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-setthreadexecutionstate)
- [Windows 锁屏调用](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-lockworkstation)与[会话锁定状态](https://learn.microsoft.com/en-us/windows/win32/api/wtsapi32/ns-wtsapi32-wtsinfoex_level1_w)
- [共享相机取帧](https://learn.microsoft.com/en-us/windows/apps/develop/camera/process-media-frames-with-mediaframereader)
- [当前用户数据保护范围](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.dataprotectionscope?view=netframework-4.8.1)
