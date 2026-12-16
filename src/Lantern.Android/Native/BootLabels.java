package com.lantern.transfer;

// Available before the managed runtime starts. No Android framework dependency.
final class BootLabels {
    private static int index=-1;
    static void select(String language) {
        index="zh-Hant".equals(language)?0:"en".equals(language)?1:"ja".equals(language)?2:"ko".equals(language)?3:-1;
    }
    static String t(String raw) {
        if(index<0)return raw;
        String key=raw.trim();
        String[] forms;
        switch(key) {
            case "闪传 Lantern": forms=new String[]{"閃傳 Lantern","Lantern","Lantern","Lantern"};break;
            case "同一网络，文件轻松互传": forms=new String[]{"同一網路，檔案輕鬆互傳","Same network, files easily transferred","同じネットワークでファイルが簡単にやり取りできます","같은 네트워크에서 파일이 쉽게 전송됩니다"};break;
            case "原生 Application.attachBaseContext 完成；准备初始化 Provider / .NET runtime": forms=new String[]{"原生 Application.attachBaseContext 完成；準備初始化 Provider / .NET runtime","Native Application.attachBaseContext completed; preparing to initialize Provider / .NET runtime","ネイティブ Application.attachBaseContext が完了；Provider / .NET runtime の初期化準備中","원생 Application.attachBaseContext 완료; Provider / .NET 런타임 준비"};break;
            case "原生 Application.onCreate 完成；准备创建 MainActivity": forms=new String[]{"原生 Application.onCreate 完成；準備建立 MainActivity","Native Application.onCreate completed; preparing to create MainActivity","ネイティブ Application.onCreate が完了；MainActivity の作成準備中","원생 Application.onCreate 완료; MainActivity 생성 준비"};break;
            case "原生启动进程，尚未加载 .NET": forms=new String[]{"原生啟動程序，尚未載入 .NET","Native process started, .NET not yet loaded","ネイティブの起動プロセス；.NET まだ読み込み中","원생 프로세스 시작; .NET 로드 전"};break;
            case "未知": forms=new String[]{"未知","Unknown","未知","알 수 없음"};break;
            case "Lantern Android 0.7.49\n来源：原生 Java 未捕获异常\n设备：": forms=new String[]{"Lantern Android 0.7.49\n來源：原生 Java 未捕獲異常\n裝置：","Lantern Android 0.7.49\nSource: Uncaught exception in native Java\nDevice:","Lantern Android 0.7.49\nソース：ネイティブ Java 未捕獲例外\nデバイス：","Lantern Android 0.7.49\n원생 Java 미수용 예외\n장치:"};break;
            case "时间：": forms=new String[]{"時間：","Time:","時間：","시간:"};break;
            case "进程：": forms=new String[]{"程序：","Process:","プロセス：","프로세스:"};break;
            case "阶段：": forms=new String[]{"階段：","Phase:","フェーズ：","단계:"};break;
            case "线程：": forms=new String[]{"執行緒：","Thread:","スレッド：","스레드:"};break;
            case "完整 Java 异常：": forms=new String[]{"完整 Java 異常：","Full Java exception:","完全な Java 例外：","완전한 Java 예외:"};break;
            case "[诊断已截断]": forms=new String[]{"[診斷已截斷]","[Diagnosis truncated]","[診断が切り取られています]","[진단이 잘림]"};break;
            case "Lantern Android 0.7.49\n系统记录的上次异常退出\n设备：": forms=new String[]{"Lantern Android 0.7.49\n系統記錄的上次異常退出\n裝置：","Lantern Android 0.7.49\nLast exception recorded by the system\nDevice:","Lantern Android 0.7.49\nシステムが記録した最後の例外終了\nデバイス：","Lantern Android 0.7.49\n시스템이 기록한 마지막 예외 종료\n장치:"};break;
            case "退出原因：": forms=new String[]{"退出原因：","Exit reason:","終了原因：","종료 원인:"};break;
            case "/ 状态：": forms=new String[]{"/ 狀態：","/ Status:","/ 状態：","/ 상태:"};break;
            case "说明：": forms=new String[]{"說明：","Note:","説明：","설명:"};break;
            case "系统 trace（Base64）：": forms=new String[]{"系統 trace（Base64）：","System trace (Base64):","システムトレース（Base64）：","시스템 trace (Base64):"};break;
            case "系统未保留详细堆栈；请复制以上退出原因。": forms=new String[]{"系統未保留詳細堆疊；請複製以上退出原因。","System did not retain detailed stack; please copy the above exit reason.","システムが詳細なスタックを保持していません；上記の終了原因をコピーしてください。","시스템이 상세 스택을 보존하지 않음; 위의 종료 원인을 복사하십시오."};break;
            case "系统堆栈暂不可读取：": forms=new String[]{"系統堆疊暫不可讀取：","System stack trace unavailable:","システムのスタックを取得できません：","시스템 스택을 읽을 수 없습니다:"};break;
            case "检测到上次启动异常\n请先复制诊断信息，再重试启动。": forms=new String[]{"檢測到上次啟動異常\n請先複製診斷資訊，再重試啟動。","Detected last startup exception\nPlease copy diagnostic information first, then retry starting.","前回の起動で例外が発生しました\n診断情報をまずコピーし、再起動してください。","이전 시작 예외가 감지되었습니다\n진단 정보를 먼저 복사한 후 다시 시작하십시오."};break;
            case "复制诊断信息": forms=new String[]{"複製診斷資訊","Copy diagnostic information","診断情報のコピー","디버그 정보 복사"};break;
            case "Lantern 启动诊断": forms=new String[]{"Lantern 啟動診斷","Lantern startup diagnostics","Lantern の起動診断","Lantern 시작 진단"};break;
            case "诊断已复制": forms=new String[]{"診斷已複製","Diagnosis copied","診断がコピーされました","진단이 복사되었습니다"};break;
            case "重试启动": forms=new String[]{"重試啟動","Retry start","再起動を試す","재시작"};break;
            case "Lantern 0.7.49\n无法打开主界面：": forms=new String[]{"Lantern 0.7.49\n無法開啟主介面：","Lantern 0.7.49\nCannot open main interface:","Lantern 0.7.49\n主画面を開けられません：","Lantern 0.7.49\n주 화면 열 수 없습니다："};break;
            default: return raw;
        }
        return raw.replace(key,forms[index]);
    }
}
