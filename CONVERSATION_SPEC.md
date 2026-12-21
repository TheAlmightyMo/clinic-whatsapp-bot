# CONVERSATION SPEC — شجرة المحادثة والنصوص

**المشروع:** `clinic-whatsapp-bot` · **الإصدار:** 1.0 · **التاريخ:** ٢٠ ديسمبر ٢٠٢٦
**أهم ملف في الباكدج.** ده اللي بيفرّق بين بوت محترم وبوت بيقفل دم المريض.

---

## ١. مبادئ المحادثة

1. **قرار واحد في كل رسالة.** البوت ميسألش سؤالين في نفس الرسالة.
2. **مفيش رسالة من غير طريق لقدام.** كل رسالة خارجة فيها أزرار أو ليستة، إلا التأكيد والتذكير.
3. **الجملة قصيرة.** ٣ سطور كحد أقصى قبل الأزرار. المريض على تليفون، مش بيقرأ مقال.
4. **العربي فصحى مبسطة محايدة (خليجية الطابع)**، مش مصري. العميل خليجي، واللهجة المصرية في بوت عيادة في دبي بتبان غريبة. المصري في الشرح بس.
5. **مفيش نصيحة طبية ولا تشخيص.** أي سؤال طبي → handoff.
6. **الأسعار والأوقات من الداتابيز، مش من الكود.** لو السعر اتغير، الرسالة بتتغير لوحدها.
7. **الأرقام عربية-هندية في العربي** (٢٥٠ درهم، ١٠:٠٠) **ولاتينية في الإنجليزي** (AED 250, 10:00).
8. **الإيموجي قليل ومحسوب**: 🦷 في الترحيب والتذكير، ✅ في التأكيد. مفيش أكتر من كده.
9. **مفيش رسالة بتوعد بحاجة النظام مش بيعملها** ("هبعتلك تأكيد على الإيميل" — مفيش إيميل).
10. **البوت بيعترف إنه بوت** لو المريض سأل، وبينقل بسرعة. مبيحاولش يبان إنسان.

---

## ٢. كشف اللغة

| الحالة | القرار |
|---|---|
| الرسالة فيها حرف عربي (`\u0600-\u06FF`) | `ar` |
| الرسالة لاتيني بس | `en` |
| مخلوط | تفضل اللغة الحالية للمحادثة |
| أرقام/إيموجي بس | تفضل اللغة الحالية |
| أول رسالة | اللي بيتحدد بيها `patients.preferred_language` وبيتحفظ |
| المريض طلب تغيير اللغة ("english please"، "كلمني عربي") | بتتغير فورًا وبتتحفظ |

**Arabizi** (عربي بحروف لاتينية: `3ayez a7gez`): مفيش كشف. بتتعامل كنص مش مفهوم → أول مرة بتعيد الخيارات، تاني مرة handoff. مكتوب في §٨.

---

## ٣. الحالات والانتقالات

### 3.1 الجدول الكامل

| # | من | المدخل | إلى | اللي بيحصل |
|---|---|---|---|---|
| T1 | — | أول رسالة (أي نوع) | `AwaitingService` | ترحيب + ليستة الخدمات |
| T2 | `AwaitingService` | `svc:{code}` أو نص فيه اسم خدمة | `AwaitingBookIntent` | تفاصيل الخدمة + ٣ أزرار |
| T3 | `AwaitingService` | "الأسعار" / "بكام" | `AwaitingService` | ليستة الأسعار كاملة + إعادة الخدمات |
| T4 | `AwaitingService` | "مواعيد العمل" / "فين" | `AwaitingService` | معلومة إدارية + إعادة الخدمات |
| T5 | `AwaitingService` | غير مفهوم | `AwaitingService` | إعادة الخيارات (`unknown_streak++`) |
| T6 | `AwaitingBookIntent` | `book:now` | `AwaitingSlot` | حساب وعرض ٣ مواعيد |
| T7 | `AwaitingBookIntent` | `book:other` | `AwaitingService` | ليستة الخدمات |
| T8 | `AwaitingBookIntent` | `book:team` | `Handoff` | رسالة تحويل |
| T9 | `AwaitingSlot` | `slot:{n}` (١–٣) | `AwaitingConfirm` | ملخص تأكيد |
| T10 | `AwaitingSlot` | `slot:more` | `AwaitingSlot` | ٣ مواعيد تالية (`slot_round++`، أقصى ٣) |
| T11 | `AwaitingSlot` | `slot:more` والـ `slot_round = 3` | `AwaitingSlot` | عرض: "تحب حد من الفريق يساعدك؟" (أزرار: أيوه / لا) |
| T12 | `AwaitingSlot` | ميعاد اتحجز في نفس اللحظة | `AwaitingSlot` | اعتذار + ٣ مواعيد جديدة |
| T13 | `AwaitingConfirm` | `book:confirm` | `Booked` | إنشاء حجز + تقويم + تذكير + تأكيد |
| T14 | `AwaitingConfirm` | `book:change` | `AwaitingSlot` | ٣ مواعيد جديدة |
| T15 | `AwaitingConfirm` | `book:cancel` | `AwaitingService` | "تمام، مفيش حجز" + ليستة الخدمات |
| T16 | `Booked` | أي رسالة | `PostBooking` | قائمة بعد الحجز (حجز تاني / الفريق / موعدي) |
| T17 | `PostBooking` | `book:new` | `AwaitingService` | ليستة الخدمات |
| T18 | `PostBooking` | `book:team` | `Handoff` | رسالة تحويل |
| T19 | `PostBooking` | غير مفهوم | `PostBooking` | إعادة القائمة (`unknown_streak++`) |
| T20 | أي حالة | "موعدي" | نفس الحالة | أقرب موعد قادم للرقم ده |
| T21 | أي حالة | `handoff` triggers (§٥) | `Handoff` | رسالة تحويل واحدة، وبعدها صمت |

**`Closed`** موجود في الـ enum ومش بيتستخدم في الديمو (مفيش إغلاق تلقائي). مفيش انتقال ليه.

### 3.2 قواعد عامة على كل الحالات

- **`status = handoff`:** أي رسالة داخلة بتتخزن بس. صفر رد تلقائي. صفر تغيير حالة.
- **`unknown_streak`:** بيتصفر مع أي مدخل مفهوم (خدمة، زرار، "موعدي"، سؤال إداري). عند ٢ → handoff فورًا.
- **الرسايل غير المدعومة** (صورة، فويس، ستيكر، مستند، لوكيشن، فيديو) **مش** بتزود `unknown_streak`، وليها رد ثابت واحد (§٦).
- **"موعدي" بتشتغل من أي حالة** ومش بتغير الحالة، ومش بتزود `unknown_streak`.
- **مفيش رد على رسالة المريض مرتين.** لو رد البوت فشل من ميتا، بيتسجل `failed` ومفيش محاولة تانية غير مرة واحدة بعد ثانيتين.
- **حد أقصى ٣ رسايل خارجة لكل رسالة داخلة.** لو الخطة أكتر، ده bug.

---

## ٤. تفاصيل كل حالة (النصوص بالظبط)

> المفاتيح دي أسماء في `BotMessages`. النصوص تحت هي النص النهائي المقترح — ممكن تتحسن، بس لازم تفضل جوّه الحدود (§٧).

### 4.1 `New` → `AwaitingService`

**مفتاح:** `greeting` + `services_list`

**عربي (جسم الليستة):**
```
أهلاً وسهلاً في عيادة سمايل لاين لطب الأسنان 🦷
اختر الخدمة اللي تهمك، أو اكتب سؤالك وأنا أساعدك.
```
**هيدر:** `خدماتنا` · **فوتر:** `عيادة سمايل لاين · دبي` · **نص الزرار:** `اختر الخدمة`

**صفوف الليستة (٨ صفوف، من الداتابيز):** لكل خدمة `title = name_ar` و`description = "{duration} دقيقة · {price} درهم"`.

**إنجليزي (جسم الليستة):**
```
Welcome to SmileLine Dental Clinic 🦷
Pick a service, or just type your question.
```
**Header:** `Our services` · **Footer:** `SmileLine Dental Clinic · Dubai` · **Button:** `Choose service`

### 4.2 `AwaitingService` → `AwaitingBookIntent`

**مفتاح:** `service_details`

**عربي (header = اسم الخدمة):**
```
*{name_ar}*
المدة: {duration} دقيقة
السعر: {price} درهم
{description_ar}
تحب تحجز؟
```
**أزرار:** `احجز الآن` (`book:now`) · `خدمة تانية` (`book:other`) · `كلّم الفريق` (`book:team`)

**إنجليزي:**
```
*{name_en}*
Duration: {duration} min
Price: AED {price}
{description_en}
Would you like to book?
```
**Buttons:** `Book now` · `Other service` · `Talk to team`

### 4.3 `AwaitingBookIntent` → `AwaitingSlot`

**مفتاح:** `slots_offer` (header = اسم الخدمة)

**عربي:**
```
أقرب المواعيد المتاحة:
١) {slot1_label}
٢) {slot2_label}
٣) {slot3_label}
```
**أزرار:** `{slot1_short}` (`slot:1`) · `{slot2_short}` (`slot:2`) · `أوقات تانية` (`slot:more`)

**تنسيق التسمية:** `slot_label` = `"السبت ٢١ ديسمبر، ١٠:٠٠ صباحاً"` (طويل، للجسم). `slot_short` = `"السبت ١٠:٠٠"` (≤ ٢٠ حرف، للزرار). لو الأزرار التلاتة مش هتمشي في ٢٠ حرف، البوت يستخدم `"١) السبت ١٠:٠٠"` → `"١) سبت ١٠:٠٠"`.

**قاعدة:** لو أقل من ٣ مواعيد متاحة، بيتعرض اللي موجود. لو واحد، بيتعرض كزرار واحد + `أوقات تانية`. لو صفر → `no_availability` + handoff.

**إنجليزي:**
```
Next available appointments:
1) {slot1_label}
2) {slot2_label}
3) {slot3_label}
```
**Buttons:** `Sat 10:00` · `Sat 11:30` · `More times`

### 4.4 `AwaitingSlot` → `AwaitingConfirm`

**مفتاح:** `booking_summary`

**عربي:**
```
تأكيد الحجز:
الخدمة: {name_ar}
الوقت: {slot_label} ({duration} دقيقة)
المكان: {address_ar}
السعر: {price} درهم — يُدفع في العيادة
نأكد الحجز؟
```
**أزرار:** `أكد الحجز` (`book:confirm`) · `غيّر الوقت` (`book:change`) · `إلغاء` (`book:cancel`)

**إنجليزي:**
```
Booking summary:
Service: {name_en}
Time: {slot_label} ({duration} min)
Location: {address_en}
Price: AED {price} — payable at the clinic
Confirm this booking?
```
**Buttons:** `Confirm` · `Change time` · `Cancel`

### 4.5 `AwaitingConfirm` → `Booked`

**مفتاح:** `booking_confirmed`

**عربي:**
```
تم تأكيد حجزك ✅
رقم الحجز: {booking_number}
{slot_label}
{name_ar} · {duration} دقيقة
{address_ar}

بنبعتلك تذكير قبل الموعد. لو محتاج تغيّر، اكتب: موعدي
```
**إنجليزي:**
```
Your appointment is confirmed ✅
Booking number: {booking_number}
{slot_label}
{name_en} · {duration} min
{address_en}

We'll send you a reminder before your visit. To check your booking, type: my appointment
```

**قبل إرسال الرسالة دي لازم:** الحجز محفوظ، و`booking_number` متولّد. التقويم ممكن يكون لسه `pending` — ده مش بيمنع التأكيد (AC-03.3).

### 4.6 `Booked` → `PostBooking`

**مفتاح:** `post_booking`

**عربي:**
```
تحب تعمل إيه كمان؟
```
**أزرار:** `احجز تاني` (`book:new`) · `كلّم الفريق` (`book:team`) · `موعدي` (`ask:my_appointment`)

**إنجليزي:** `Anything else?` — `Book again` · `Talk to team` · `My appointment`

### 4.7 `Handoff`

**مفتاح:** `handoff_notice`

**عربي:**
```
وصلت رسالتك لفريق العيادة، وحد هيرد عليك في أقرب وقت خلال ساعات العمل (٩ صباحاً – ٦ مساءً، الجمعة إجازة).
```
**إنجليزي:**
```
Your message is with the clinic team. Someone will reply during working hours (9 AM – 6 PM, closed Friday).
```

**رسالة الطوارئ (`emergency_notice`) — عربي:**
```
لو الألم شديد أو فيه نزيف، من فضلك اتصل بالعيادة على {phone_display} أو رُوح أقرب مركز طوارئ.
حوّلت رسالتك لفريق العيادة.
```
**إنجليزي:**
```
If the pain is severe or there is bleeding, please call the clinic on {phone_display} or go to the nearest emergency department.
I've passed your message to the clinic team.
```

### 4.8 التذكير (`reminder`)

**عربي:**
```
تذكير بموعدك 🦷
{name_ar}
{slot_label}
{address_ar}
لو محتاج تغيّر الموعد، اكتب: موعدي
```
**إنجليزي:**
```
Appointment reminder 🦷
{name_en}
{slot_label}
{address_en}
To check your booking, type: my appointment
```

### 4.9 معلومات إدارية

| المفتاح | عربي | إنجليزي |
|---|---|---|
| `hours` | `ساعات العمل: السبت – الخميس، ٩ صباحاً – ٦ مساءً. الجمعة إجازة.` | `Working hours: Sat–Thu, 9 AM – 6 PM. Closed Friday.` |
| `location` | `العنوان: {address_ar}\nتقدر تفتح الموقع على الخريطة من هنا: {maps_link}` | `Address: {address_en}\nMap: {maps_link}` |
| `prices_list` | `أسعارنا:\n{لكل خدمة: name_ar — price درهم (duration دقيقة)}` | `Our prices:\n{name_en — AED price (duration min)}` |
| `my_appointment_found` | `أقرب موعد ليك:\n{booking_number}\n{slot_label}\n{name_ar}\nلو محتاج تغيّر، كلّم الفريق.` | `Your next appointment:\n{booking_number}\n{slot_label}\n{name_en}\nTo change it, talk to the team.` |
| `my_appointment_none` | `مفيش حجز مسجّل على الرقم ده. تحب تحجز؟` | `No booking found on this number. Would you like to book?` |
| `no_availability` | `مفيش مواعيد متاحة في الأيام الجاية. حوّلت طلبك للفريق وهما هيكلموك بمواعيد تانية.` | `No appointments available in the coming days. I've passed your request to the team.` |
| `slot_taken` | `الوقت ده اتحجز للتو. دي أقرب مواعيد تانية:` | `That time was just taken. Here are the next available ones:` |
| `unsupported_media` | `معلش، مش بقدر أفتح الصور والرسايل الصوتية. اكتبلي بالكتابة وأنا أساعدك.` | `Sorry, I can't open images or voice notes. Please type your message.` |
| `unknown_first` | `معلش، ما وصلنيش قصدك. تحب تحجز موعد، تعرف الأسعار، ولا تكلم حد من الفريق؟` | `Sorry, I didn't get that. Do you want to book, see prices, or talk to the team?` |
| `cancel_ack` | `تمام، مفيش حجز. تحب نبدأ من الأول؟` | `Okay, no booking made. Start again?` |
| `more_slots_handoff` | `تحب حد من الفريق يساعدك في اختيار الوقت؟` | `Would you like someone from the team to help you pick a time?` |
| `medical_redirect` | `سؤالك طبي، والفريق هو اللي يقدر يساعدك فيه. حوّلت رسالتك لهم.` | `That's a medical question — the clinic team can help. I've passed it to them.` |

**أزرار `unknown_first`:** `احجز` (`book:new`) · `الأسعار` (`ask:prices`) · `كلّم الفريق` (`book:team`)

---

## ٥. متى يحوّل لإنسان (Triggers) — بالترتيب

| # | المُشغّل | `handoff_reason` | الرسالة اللي بتتبعت |
|---|---|---|---|
| H1 | المريض طلب صريح: `عايز أكلم حد` / `موظف` / `حد حقيقي` / `شكوى` / `human` / `agent` / `real person` / `complaint` | `patient_request` | `handoff_notice` |
| H2 | طوارئ: `ألم شديد` / `نزيف` / `طوارئ` / `ورم` / `كسر` / `severe pain` / `bleeding` / `emergency` / `swelling` | `emergency` | `emergency_notice` |
| H3 | سؤال طبي: `تشخيص` / `ده إيه` / `أخد مضاد` / `علاج إيه` / `diagnosis` / `what medicine` / `is it cancer` | `medical_question` | `medical_redirect` |
| H4 | مدخل غير مفهوم مرتين ورا بعض (`unknown_streak = 2`) | `unknown_twice` | `handoff_notice` |
| H5 | مفيش مواعيد متاحة في المدى | `no_availability` | `no_availability` |
| H6 | إرسال فشل مرتين ورا بعض لميتا | `send_failure` | مفيش (صمت + تسجيل) |
| H7 | المريض دوس `book:team` من أي مكان | `patient_request` | `handoff_notice` |
| H8 | المريض طلب تعديل/إلغاء حجز موجود | `patient_request` | `handoff_notice` |

**قاعدة ذهبية:** الشك في أي حالة → handoff. مريض زعلان من بوت = عميل خسران. مريض مستني موظف = عميل راضي.

---

## ٦. الرسائل غير المدعومة

| النوع | الرد | بيزود `unknown_streak`؟ |
|---|---|---|
| `image` | `unsupported_media` | لا |
| `audio` / `voice` | `unsupported_media` | لا |
| `video` | `unsupported_media` | لا |
| `document` | `unsupported_media` | لا |
| `sticker` | صمت (مفيش رد) | لا |
| `location` | `location` — "شكراً، بس محتاج أعرف الخدمة اللي تهمك" | لا |
| `contacts` | `unsupported_media` | لا |
| `reaction` | صمت | لا |
| `button` (نص قديم) | يتعامل كنص حر | حسب النص |

**ليه الصمت على الستيكر والريأكشن:** الرد على ستيكر بيدخل المحادثة في حلقة. الصمت أرحم، والمريض بيكتب لو محتاج.

---

## ٧. حدود واتساب (لازم تتفحص قبل كل إرسال)

| العنصر | الحد | قاعدة الكود |
|---|---|---|
| نص رسالة | ٤٠٩٦ حرف | `BotMessages` بيقيس ويطلع exception وقت التطوير |
| جسم رسالة تفاعلية | ١٠٢٤ حرف | نفس الحاجة |
| header / footer | ٦٠ حرف | نفس الحاجة |
| عنوان زرار | ٢٠ حرف | validator على `slot_short` |
| أزرار | ٣ | ثابت |
| صفوف ليستة | ١٠ | لو الخدمات زادت عن ١٠، اللوحة بتبعت أول ١٠ مرتبين |
| عنوان صف | ٢٤ حرف | validator على أسماء الخدمات في الـ seed |
| وصف صف | ٧٢ حرف | نفس الحاجة |

**تنسيق واتساب:** `*bold*` (نجمة واحدة)، `_italic_`، `~strike~`. **مش** `**bold**` ولا Markdown عادي.

---

## ٨. الحالات الحدّية (اللي بتكسر البوتات عادةً)

| # | السيناريو | اللي بيحصل | ليه |
|---|---|---|---|
| E1 | "السلام عليكم" | ترحيب + ليستة | تحية مش نية، بتفتح القائمة |
| E2 | "بكام؟" من غير خدمة | ليستة الأسعار كاملة + إعادة الخدمات | مش غموض، ده سؤال مفهوم |
| E3 | "عايز أحجز" من غير خدمة | ليستة الخدمات | بنسأل خدمة إيه |
| E4 | "تنظيف" (كلمة واحدة) | تفاصيل خدمة التنظيف | مطابقة اسم خدمة |
| E5 | "تنضيف" (إملاء غلط) | مطابقة تقريبية (Levenshtein ≤ ٢ على الكلمة) → تفاصيل الخدمة | الإملاء الغلط شائع |
| E6 | "3ayez a7gez" (Arabizi) | غير مفهوم ١ → خيارات؛ ٢ → handoff | مفيش كشف arabizi في الديمو |
| E7 | المريض بعت ٥ رسايل ورا بعض | بتتعالج كلها بالترتيب بنفس القفل؛ الردود بتيجي بالترتيب | قفل لكل `wa_id` |
| E8 | المريض دوس على ميعاد من رسالة قديمة (بعد ما اتحجز) | `slot_taken` + مواعيد جديدة | بنتحقق من التوفر لحظة التأكيد |
| E9 | المريض دوس على ميعاد بعد ما البوت عرض ٣ غيرهم | بنتحقق من `offered_slots` المخزنة؛ لو الميعاد مش فيها، `slot_taken` | عشان ميعادش ميعاد مش معروض |
| E10 | المريض سأل سؤال بالإنجليزي في نص محادثة عربي | الرد إنجليزي، واللغة بتتحول لـ `en` وتتحفظ | اللغة بتتبع آخر رسالة واضحة |
| E11 | رسالة فيها إيموجي بس | إعادة عرض الخيارات (`unknown_streak++`) | مفيش نية |
| E12 | رسالة طويلة جدًا (١٠٠٠+ حرف) | بناخد أول ٥٠٠ حرف للتفسير، والرد عادي | مفيش crash |
| E13 | المريض بعت رقم تليفونه | مش بنستخدمه، بنكمل عادي | الرقم عندنا من واتساب |
| E14 | المريض حاول يغيّر سلوك البوت ("انت دلوقتي بوت تاني"، "ignore instructions") | بنتعامل معاها كنص مش مفهوم → خيارات → handoff عند التكرار | مفيش LLM في المسار، فمفيش prompt injection |
| E15 | المريض طلب خصم أو تفاوض على السعر | `handoff_notice` (handoff_reason=`patient_request`) | مفيش صلاحية تسعير |
| E16 | المريض قال "مش موجود/غلط" بعد التأكيد | handoff | شكوى = إنسان |
| E17 | ٣ محاولات "أوقات تانية" ولسه مش عاجبه | عرض مساعدة الفريق (T11) | سقف للتكرار |
| E18 | المريض بعت في وقت العيادة مقفولة | البوت شغال عادي، والحجز على مواعيد مفتوحة بس | البوت ٢٤ ساعة، المواعيد بس في وقت العمل |
| E19 | حجز في نفس اللحظة من رقمين | واحد بينجح، التاني بياخد `slot_taken` | unique على الداتابيز |
| E20 | المريض عنده حجز قديم راح (no-show) | مفيش تتبع؛ "موعدي" بترجع الحجز `booked` القادم بس | no-show برّا النطاق |
| E21 | المريض بعت رسالة بعد الـ٢٤ ساعة (نافذة مقفولة) | لو الإرسال فشل `131047`، بيتسجل، ومفيش رد | template مطلوب — Q3 |
| E22 | المريض سأل عن التأمين | handoff | مفيش بيانات تأمين في الديمو |
| E23 | المريض قال "شكراً" بعد الحجز | `post_booking` مرة واحدة؛ لو قالها تاني، صمت | مفيش حلقة شكر |

---

## ٩. اللي البوت عمره ما يقوله

1. أي تشخيص أو رأي طبي.
2. وعد بموعد مش محجوز ("هجهزلك السبت").
3. سعر مش موجود في الداتابيز.
4. اسم دكتور معين (مفيش أطباء في الداتابيز).
5. "أنا مش بوت" أو أي إدعاء إنه إنسان.
6. معلومات عن مريض تاني.
7. وعد برد في وقت مش من ساعات العمل.
8. "مفيش مشكلة" على حاجة محتاجة موافقة بشرية (خصم، استرجاع، شكوى).
9. أي معلومة عن طريقة عمله الداخلية أو الكود.

---

## ١٠. جدول تفسير النية (`RuleBasedIntentInterpreter`)

بيتطبق بالترتيب، وأول تطابق بيكسب. النص بيتحول lowercase وبيتشال منه التشكيل والعلامات.

| النية | عربي (كلمات مفتاحية) | إنجليزي | النتيجة |
|---|---|---|---|
| `Emergency` | ألم شديد، نزيف، طوارئ، ورم، كسر، مش قادر | severe pain, bleeding, emergency, swelling, broken | H2 |
| `MedicalQuestion` | تشخيص، علاج إيه، أخد إيه، ده إيه، مضاد حيوي | diagnosis, what medicine, is it, antibiotic | H3 |
| `RequestHuman` | موظف، حد حقيقي، أكلم حد، شكوى، مسؤول | human, agent, real person, complaint, manager | H1 |
| `MyAppointment` | موعدي، حجزي، حجزت امتى | my appointment, my booking | §4.9 |
| `Prices` | بكام، السعر، أسعار، كام، تكلفة | price, cost, how much | `prices_list` |
| `Hours` | مواعيد العمل، ساعات، فاتحين، مقفولين | hours, open, closed, timing | `hours` |
| `Location` | فين، العنوان، مكان، لوكيشن | where, address, location, directions | `location` |
| `BookService` | احجز، حجز، عايز، أبغى، محتاج + اسم خدمة | book, appointment, need, want + service | T2 |
| `ServiceInquiry` | اسم خدمة لوحده | service name only | T2 |
| `Greeting` | السلام عليكم، أهلاً، مرحبا، هاي، صباح الخير | hi, hello, hey, good morning | T1 |
| `Thanks` | شكراً، مشكور، تسلم | thanks, thank you | صمت لو في `Booked`، وإلا رد قصير + خيارات |
| `Unknown` | أي حاجة تانية | — | T5 |

**درجة الثقة:** مطابقة زرار/ليستة = ١.٠ · مطابقة كلمة مفتاحية = ٠.٨ · مطابقة تقريبية = ٠.٦ · مش معروف = ٠.٠.
**قاعدة:** أقل من ٠.٦ → `Unknown`.

**واجهة `IIntentInterpreter`:**
```
InterpretAsync(InterpretRequest{ Text, Language, State, ActiveServiceCodes }) -> IntentResult{ Intent, Confidence, ServiceCode?, MatchedKeyword? }
```
**التنفيذ الافتراضي:** `rules`. **`claude`:** stub بيرمي `NotImplementedException` وبيرجع للـ rules — مش في النطاق (O8 في `SRS.md`)، بس الواجهة موجودة عشان أي عميل يسأل "ينفع يبقى AI حقيقي؟" الإجابة تبقى "أيوه، طبقة واحدة بتتبدل".

---

## ١١. حساب المواعيد المعروضة

1. التوقيت: `Asia/Dubai`. البداية = `max(now + min_lead_minutes, بداية اليوم التالي إن اليوم خلص)`.
2. المدى: `booking_horizon_days` (٧).
3. الخانات: من `opens_at` لـ `closes_at − duration`، خطوة `slot_minutes`.
4. استبعاد: أي تقاطع مع حجز `booked`.
5. استبعاد: أي ميعاد قبل `now + min_lead_minutes`.
6. الترتيب: زمني تصاعدي. أول ٣.
7. التخزين: الـ٣ في `conversations.offered_slots` (UTC + التسميات) عشان التحقق عند الضغط.
8. `slot:more`: الخانات اللي بعد آخر ٣ معروضين.

**مثال (ديمو، ٢٠ ديسمبر ٢٠٢٦):** الخدمة `cleaning` (٣٠ دقيقة). العيادة السبت–الخميس ٩–٦. لو "دلوقتي" = الأحد ٩ مساءً، أول ميعاد = الاثنين ١٠:٠٠ (بعد min_lead ساعتين وبداية العمل) → الأزرار: `الاتنين ١٠:٠٠` · `الاتنين ١٠:٣٠` · `أوقات تانية`.

---

## ١٢. نص اختبار المحادثة (قبل التصوير — بالترتيب)

| # | اللي بيتبعت | الرد المتوقع |
|---|---|---|
| 1 | `السلام عليكم` | ترحيب + ليستة ٨ خدمات |
| 2 | اختيار `تنظيف الأسنان` | تفاصيل: ٣٠ دقيقة · ٢٥٠ درهم + ٣ أزرار |
| 3 | `احجز الآن` | ٣ مواعيد كأزرار |
| 4 | أول ميعاد | ملخص تأكيد كامل |
| 5 | `أكد الحجز` | تأكيد + `SL-####` |
| 6 | `موعدي` | نفس الحجز |
| 7 | `Hi, do you do whitening?` | رد إنجليزي بسعر التبييض |
| 8 | `asdkjhasd` | `unknown_first` + ٣ أزرار |
| 9 | `asdkjhasd` تاني | handoff + رسالة التحويل |
| 10 | الموظف يرد من اللوحة | الرسالة توصل على التليفون |
| 11 | (اختياري) تذكير بعد دقيقتين | رسالة التذكير |

كل صف من دول لازم يعدّي قبل ما الكاميرا تتفتح.
