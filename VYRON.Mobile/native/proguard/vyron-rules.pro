# VYRON v7.24 — regras do R8 (encolher e embaralhar o código da versão de lançamento).
# O Capacitor, o LiveKit, o Firebase e o AndroidX já trazem as regras deles; aqui só o que é do VYRON.

# O plugin VyronNative: a página chama os comandos PELO NOME (@PluginMethod) e o Android chama os retornos das
# perguntas (@ActivityCallback) — o Capacitor já protege isso; repetido aqui para nunca depender só dele.
-keep class br.com.vyronbr.app.VyronNativePlugin {
    @com.getcapacitor.PluginMethod public <methods>;
    @com.getcapacitor.annotation.ActivityCallback <methods>;
}
# Serviços, recebedores e a tela principal (o Android cria pelo nome do manifesto; o AAPT já protege)
-keep class br.com.vyronbr.app.MainActivity
-keep class br.com.vyronbr.app.*Service
-keep class br.com.vyronbr.app.*Receiver

# Pilhas de erro legíveis com o mapping.txt (linha e arquivo), sem expor os nomes originais
-keepattributes SourceFile,LineNumberTable
-renamesourcefileattribute SourceFile
