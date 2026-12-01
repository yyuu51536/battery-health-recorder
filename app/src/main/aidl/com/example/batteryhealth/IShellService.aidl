package com.example.batteryhealth;

interface IShellService {
    // Shizuku が規定する破棄用トランザクション
    void destroy() = 16777114;

    // shell (uid 2000) または root 権限でコマンドを実行し、stdout+stderr を返す
    String exec(String command) = 1;
}
