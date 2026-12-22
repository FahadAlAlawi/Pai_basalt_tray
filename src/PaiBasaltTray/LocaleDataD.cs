namespace PaiBasaltTray;

/// <summary>Переводы (часть D): страница «Чат».
/// Порядок языков в массивах: en, ar, es, fr, it, ko, ru, tr, zh.</summary>
internal static class LocaleDataD
{
    internal static readonly Dictionary<string, string[]> Strings = new()
    {
        ["nav.chat"] = new[] { "Chat", "الدردشة", "Chat", "Chat", "Chat", "채팅", "Чат", "Sohbet", "聊天" },
        ["chat.sub"] = new[]
        {
            "Talk to the loaded model: text, images and files",
            "تحدث مع النموذج المحمّل: نصوص وصور وملفات",
            "Habla con el modelo cargado: texto, imágenes y archivos",
            "Dialoguez avec le modèle chargé : texte, images et fichiers",
            "Parla con il modello caricato: testo, immagini e file",
            "로드된 모델과 대화: 텍스트, 이미지 및 파일",
            "Диалог с загруженной моделью: текст, изображения и файлы",
            "Yüklü modelle konuşun: metin, görseller ve dosyalar",
            "与已加载模型对话：文本、图片和文件",
        },
        ["chat.model"] = new[] { "Model", "النموذج", "Modelo", "Modèle", "Modello", "모델", "Модель", "Model", "模型" },
        ["chat.ctx"] = new[] { "Context: {0} / {1}", "السياق: {0} / {1}", "Contexto: {0} / {1}", "Contexte : {0} / {1}", "Contesto: {0} / {1}", "컨텍스트: {0} / {1}", "Контекст: {0} / {1}", "Bağlam: {0} / {1}", "上下文：{0} / {1}" },
        ["chat.clear"] = new[] { "Clear", "مسح", "Limpiar", "Effacer", "Svuota", "지우기", "Очистить", "Temizle", "清空" },
        ["chat.clear.confirm.title"] = new[] { "Clear chat?", "مسح الدردشة؟", "¿Limpiar el chat?", "Effacer le chat ?", "Svuotare la chat?", "채팅을 지울까요?", "Очистить чат?", "Sohbet temizlensin mi?", "清空聊天？" },
        ["chat.clear.confirm.text"] = new[]
        {
            "The whole conversation history will be deleted.",
            "سيتم حذف سجل المحادثة بالكامل.",
            "Se eliminará todo el historial de la conversación.",
            "Tout l'historique de la conversation sera supprimé.",
            "L'intera cronologia della conversazione verrà eliminata.",
            "대화 기록 전체가 삭제됩니다.",
            "Вся история диалога будет удалена.",
            "Tüm konuşma geçmişi silinecek.",
            "整个对话历史将被删除。",
        },
        ["chat.welcome"] = new[]
        {
            "Write a message — the loaded model will answer here. You can attach images and files (PDF, DOCX, XLSX, PPTX, TXT, code).",
            "اكتب رسالة — سيجيب النموذج المحمّل هنا. يمكنك إرفاق صور وملفات (PDF وDOCX وXLSX وPPTX وTXT والشيفرة).",
            "Escribe un mensaje: el modelo cargado responderá aquí. Puedes adjuntar imágenes y archivos (PDF, DOCX, XLSX, PPTX, TXT, código).",
            "Écrivez un message — le modèle chargé répondra ici. Vous pouvez joindre des images et des fichiers (PDF, DOCX, XLSX, PPTX, TXT, code).",
            "Scrivi un messaggio: il modello caricato risponderà qui. Puoi allegare immagini e file (PDF, DOCX, XLSX, PPTX, TXT, codice).",
            "메시지를 입력하세요 — 로드된 모델이 여기서 답변합니다. 이미지와 파일(PDF, DOCX, XLSX, PPTX, TXT, 코드)을 첨부할 수 있습니다.",
            "Напишите сообщение — загруженная модель ответит здесь. Можно прикреплять изображения и файлы (PDF, DOCX, XLSX, PPTX, TXT, код).",
            "Bir mesaj yazın — yüklü model burada yanıtlar. Görsel ve dosya ekleyebilirsiniz (PDF, DOCX, XLSX, PPTX, TXT, kod).",
            "输入消息——已加载的模型会在这里回答。可以附加图片和文件（PDF、DOCX、XLSX、PPTX、TXT、代码）。",
        },
        ["chat.input.placeholder"] = new[]
        {
            "Write a message… (Enter — send, Shift+Enter — new line)",
            "اكتب رسالة… (Enter — إرسال، Shift+Enter — سطر جديد)",
            "Escribe un mensaje… (Enter — enviar, Shift+Enter — nueva línea)",
            "Écrivez un message… (Entrée — envoyer, Maj+Entrée — nouvelle ligne)",
            "Scrivi un messaggio… (Invio — invia, Maiusc+Invio — nuova riga)",
            "메시지 입력… (Enter — 전송, Shift+Enter — 줄바꿈)",
            "Напишите сообщение… (Enter — отправить, Shift+Enter — новая строка)",
            "Bir mesaj yazın… (Enter — gönder, Shift+Enter — yeni satır)",
            "输入消息…（Enter 发送，Shift+Enter 换行）",
        },
        ["chat.send"] = new[] { "Send", "إرسال", "Enviar", "Envoyer", "Invia", "전송", "Отправить", "Gönder", "发送" },
        ["chat.stop"] = new[] { "Stop", "إيقاف", "Detener", "Arrêter", "Ferma", "중지", "Остановить", "Durdur", "停止" },
        ["chat.attach.image"] = new[] { "Attach image", "إرفاق صورة", "Adjuntar imagen", "Joindre une image", "Allega immagine", "이미지 첨부", "Прикрепить изображение", "Görsel ekle", "附加图片" },
        ["chat.attach.file"] = new[] { "Attach file", "إرفاق ملف", "Adjuntar archivo", "Joindre un fichier", "Allega file", "파일 첨부", "Прикрепить файл", "Dosya ekle", "附加文件" },
        ["chat.attach.remove"] = new[] { "Remove", "إزالة", "Quitar", "Retirer", "Rimuovi", "제거", "Убрать", "Kaldır", "移除" },

        ["chat.hint.serverOff"] = new[] { "The server is not running.", "الخادم لا يعمل.", "El servidor no está en marcha.", "Le serveur n'est pas démarré.", "Il server non è avviato.", "서버가 실행 중이 아닙니다.", "Сервер не запущен.", "Sunucu çalışmıyor.", "服务器未运行。" },
        ["chat.hint.openDash"] = new[] { "Open “Status”", "افتح «الحالة»", "Abrir «Estado»", "Ouvrir « État »", "Apri «Stato»", "‘상태’ 열기", "Открыть «Состояние»", "‘Durum’u aç", "打开“状态”" },
        ["chat.hint.noModel"] = new[]
        {
            "No model is loaded — load one on the “Status” page.",
            "لا يوجد نموذج محمّل — حمّله من صفحة «الحالة».",
            "No hay ningún modelo cargado: cárgalo en la página «Estado».",
            "Aucun modèle chargé — chargez-en un dans la page « État ».",
            "Nessun modello caricato: caricalo nella pagina «Stato».",
            "로드된 모델이 없습니다 — ‘상태’ 페이지에서 로드하세요.",
            "Модель не загружена — загрузите её на странице «Состояние».",
            "Yüklü model yok — ‘Durum’ sayfasından yükleyin.",
            "未加载模型——请在“状态”页面加载。",
        },
        ["chat.hint.asleep"] = new[]
        {
            "The model is asleep — wake it on the “Status” page.",
            "النموذج نائم — أيقظه من صفحة «الحالة».",
            "El modelo está dormido: despiértalo en la página «Estado».",
            "Le modèle est en veille — réveillez-le dans la page « État ».",
            "Il modello è in pausa: risveglialo nella pagina «Stato».",
            "모델이 절전 상태입니다 — ‘상태’ 페이지에서 깨우세요.",
            "Модель спит — разбудите её на странице «Состояние».",
            "Model uyku modunda — ‘Durum’ sayfasından uyandırın.",
            "模型处于休眠状态——请在“状态”页面唤醒。",
        },
        ["chat.hint.otherBusy"] = new[]
        {
            "The server is busy with another request — please wait…",
            "الخادم مشغول بطلب آخر — انتظر…",
            "El servidor está ocupado con otra solicitud; espera…",
            "Le serveur traite une autre requête — patientez…",
            "Il server è occupato con un'altra richiesta: attendi…",
            "서버가 다른 요청으로 바쁩니다 — 잠시 기다리세요…",
            "Сервер занят другим запросом — подождите…",
            "Sunucu başka bir istekle meşgul — bekleyin…",
            "服务器正在处理其他请求——请稍候…",
        },
        ["chat.hint.visionOff"] = new[]
        {
            "Images are unavailable: enable Vision (dynamic) in “Models → Edit…”",
            "الصور غير متاحة: فعّل Vision (dynamic) في «النماذج → تعديل…»",
            "Las imágenes no están disponibles: activa Vision (dynamic) en «Modelos → Editar…»",
            "Images indisponibles : activez Vision (dynamic) dans « Modèles → Modifier… »",
            "Immagini non disponibili: abilita Vision (dynamic) in «Modelli → Modifica…»",
            "이미지를 사용할 수 없음: ‘모델 → 편집…’에서 Vision (dynamic)을 켜세요",
            "Изображения недоступны: включите Vision (dynamic) в «Модели → Изменить…»",
            "Görseller kullanılamıyor: ‘Modeller → Düzenle…’ bölümünde Vision (dynamic) öğesini etkinleştirin",
            "图片不可用：请在“模型 → 编辑…”中启用 Vision (dynamic)",
        },

        ["chat.reasoning"] = new[] { "Reasoning", "التفكير", "Razonamiento", "Réflexion", "Ragionamento", "추론", "Размышления", "Düşünme", "思考" },
        ["chat.reasoning.tokens"] = new[] { "Reasoning · {0} tok.", "التفكير · {0} رمز", "Razonamiento · {0} tok.", "Réflexion · {0} tok.", "Ragionamento · {0} tok.", "추론 · {0} 토큰", "Размышления · {0} ток.", "Düşünme · {0} tok.", "思考 · {0} 词元" },
        ["chat.waiting"] = new[] { "Waiting for the server… {0:0} s", "في انتظار الخادم… {0:0} ث", "Esperando al servidor… {0:0} s", "En attente du serveur… {0:0} s", "In attesa del server… {0:0} s", "서버 응답 대기… {0:0} 초", "Ожидание сервера… {0:0} с", "Sunucu bekleniyor… {0:0} sn", "等待服务器… {0:0} 秒" },
        ["chat.live.tokens"] = new[] { "{0} tok. · {1:0} tok/s", "{0} رمز · {1:0} tok/s", "{0} tok. · {1:0} tok/s", "{0} tok. · {1:0} tok/s", "{0} tok. · {1:0} tok/s", "{0} 토큰 · {1:0} tok/s", "{0} ток. · {1:0} ток/с", "{0} tok. · {1:0} tok/s", "{0} 词元 · {1:0} tok/s" },
        ["chat.stats.prefill"] = new[] { "prompt {0:0} tok/s", "الموجّه {0:0} tok/s", "prompt {0:0} tok/s", "prompt {0:0} tok/s", "prompt {0:0} tok/s", "프롬프트 {0:0} tok/s", "промпт {0:0} ток/с", "prompt {0:0} tok/s", "提示 {0:0} tok/s" },
        ["chat.stats.speed"] = new[] { "{0:0} tok/s", "{0:0} tok/s", "{0:0} tok/s", "{0:0} tok/s", "{0:0} tok/s", "{0:0} tok/s", "{0:0} ток/с", "{0:0} tok/s", "{0:0} tok/s" },
        ["chat.stats.tokens"] = new[] { "{0} → {1} tok.", "{0} → {1} رمز", "{0} → {1} tok.", "{0} → {1} tok.", "{0} → {1} tok.", "{0} → {1} 토큰", "{0} → {1} ток.", "{0} → {1} tok.", "{0} → {1} 词元" },
        ["chat.stats.draft"] = new[] { "drafter {0}/{1}", "المسوّد {0}/{1}", "borrador {0}/{1}", "brouillon {0}/{1}", "bozza {0}/{1}", "드래프터 {0}/{1}", "драфтер {0}/{1}", "taslak {0}/{1}", "草稿 {0}/{1}" },
        ["chat.stats.elapsed"] = new[] { "{0:0.0} s", "{0:0.0} ث", "{0:0.0} s", "{0:0.0} s", "{0:0.0} s", "{0:0.0} 초", "{0:0.0} с", "{0:0.0} sn", "{0:0.0} 秒" },
        ["chat.copy"] = new[] { "Copy", "نسخ", "Copiar", "Copier", "Copia", "복사", "Копировать", "Kopyala", "复制" },
        ["chat.copied"] = new[] { "Copied", "تم النسخ", "Copiado", "Copié", "Copiato", "복사됨", "Скопировано", "Kopyalandı", "已复制" },
        ["chat.cancelled"] = new[] { "Stopped", "متوقف", "Detenido", "Arrêté", "Fermato", "중지됨", "Остановлено", "Durduruldu", "已停止" },
        ["chat.emptyAnswer"] = new[] { "The model returned no text.", "لم يُرجع النموذج نصًا.", "El modelo no devolvió texto.", "Le modèle n'a renvoyé aucun texte.", "Il modello non ha restituito testo.", "모델이 텍스트를 반환하지 않았습니다.", "Модель не вернула текст.", "Model metin döndürmedi.", "模型没有返回文本。" },
        ["chat.err.imageTooBig"] = new[]
        {
            "Image is larger than 32 MB and cannot be attached: {0}",
            "الصورة أكبر من 32 ميغابايت ولا يمكن إرفاقها: {0}",
            "La imagen supera 32 MB y no se puede adjuntar: {0}",
            "L'image dépasse 32 Mo et ne peut pas être jointe : {0}",
            "L'immagine supera 32 MB e non può essere allegata: {0}",
            "이미지가 32MB를 넘어 첨부할 수 없습니다: {0}",
            "Изображение больше 32 МБ и не может быть прикреплено: {0}",
            "Görsel 32 MB'tan büyük, eklenemiyor: {0}",
            "图片超过 32 MB，无法附加：{0}",
        },
        ["chat.err.fileTooBig"] = new[]
        {
            "File is larger than 64 MB and cannot be attached: {0}",
            "الملف أكبر من 64 ميغابايت ولا يمكن إرفاقه: {0}",
            "El archivo supera 64 MB y no se puede adjuntar: {0}",
            "Le fichier dépasse 64 Mo et ne peut pas être joint : {0}",
            "Il file supera 64 MB e non può essere allegato: {0}",
            "파일이 64MB를 넘어 첨부할 수 없습니다: {0}",
            "Файл больше 64 МБ и не может быть прикреплён: {0}",
            "Dosya 64 MB'tan büyük, eklenemiyor: {0}",
            "文件超过 64 MB，无法附加：{0}",
        },
        ["chat.err.notUtf8"] = new[]
        {
            "Text file is not UTF-8 and cannot be attached: {0}",
            "الملف النصي ليس بترميز UTF-8 ولا يمكن إرفاقه: {0}",
            "El archivo de texto no está en UTF-8 y no se puede adjuntar: {0}",
            "Le fichier texte n'est pas en UTF-8 et ne peut pas être joint : {0}",
            "Il file di testo non è UTF-8 e non può essere allegato: {0}",
            "텍스트 파일이 UTF-8이 아니어서 첨부할 수 없습니다: {0}",
            "Текстовый файл не в кодировке UTF-8 и не может быть прикреплён: {0}",
            "Metin dosyası UTF-8 değil, eklenemiyor: {0}",
            "文本文件不是 UTF-8 编码，无法附加：{0}",
        },
        ["chat.att.missing"] = new[] { "[attachment missing: {0}]", "[مرفق مفقود: {0}]", "[adjunto no disponible: {0}]", "[pièce jointe indisponible : {0}]", "[allegato non disponibile: {0}]", "[첨부 파일 없음: {0}]", "[вложение недоступно: {0}]", "[ek dosya yok: {0}]", "[附件不存在：{0}]" },
        ["chat.att.imageMissing"] = new[] { "image unavailable", "الصورة غير متاحة", "imagen no disponible", "image indisponible", "immagine non disponibile", "이미지 없음", "изображение недоступно", "görsel kullanılamıyor", "图片不可用" },
    };
}
