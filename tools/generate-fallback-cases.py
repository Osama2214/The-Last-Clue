"""Generate the five reviewed fallback case families (10 variants each).

The content is authored once per family: six suspects, one criminal, private scripts,
a hidden timeline, a solution and a clue chain. Variants are derived by removing
supporting suspects while keeping the criminal and the core clue chain. Character keys
and clue keys stay identical across every variant of a family.
"""
from __future__ import annotations

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "data" / "cases"

# Suspect subsets by player count. The criminal and the two core innocents are always present.
SUBSETS = {
    4: ["criminal", "core1", "core2"],
    5: ["criminal", "core1", "core2", "support1"],
    6: ["criminal", "core1", "core2", "support1"],
    7: ["criminal", "core1", "core2", "support1", "support2"],
    8: ["criminal", "core1", "core2", "support1", "support2", "support3"],
}


def c(key: str, en: str, ar: str, role_en: str, role_ar: str) -> dict:
    return {"key": key, "name": {"en": en, "ar": ar}, "role": {"en": role_en, "ar": role_ar}}


def clue(key: str, round_: int, audience: str, en: str, ar: str,
         character: str | None = None, requires: list[str] | None = None) -> dict:
    return {
        "key": key,
        "round": round_,
        "audience": audience,
        "character": character,
        "body": {"en": en, "ar": ar},
        "requires": list(requires or []),
    }


def entry(time: str, en: str, ar: str) -> dict:
    return {"time": time, "event": {"en": en, "ar": ar}}


FAMILIES: list[dict] = []


# ---------------------------------------------------------------------------
# Family 1 - The Vanished Harbor Log
# ---------------------------------------------------------------------------
FAMILIES.append({
    "key": "harbor-log",
    "title": {"en": "The Vanished Harbor Log", "ar": "سجل الميناء المختفي"},
    "briefing": {
        "en": "The original harbor log disappeared from its locked display case minutes before the museum opened. The case was found locked and the lock was intact. Several staff members were on site during the last confirmed sighting.",
        "ar": "اختفى سجل الميناء الأصلي من خزانة العرض المقفلة قبل دقائق من افتتاح المتحف. وُجدت الخزانة مقفلة والقفل سليمًا. كان عدد من الموظفين داخل المتحف وقت آخر مشاهدة مؤكدة.",
    },
    "characters": [
        c("curator", "Nadia", "نادية", "The curator who prepared the display.", "أمينة المتحف التي جهّزت العرض."),
        c("technician", "Karim", "كريم", "The technician assigned to repair the west entrance.", "الفني المكلف بإصلاح المدخل الغربي."),
        c("archivist", "Lina", "لينا", "The archivist who cataloged the harbor log.", "أمينة الأرشيف التي فهرست سجل الميناء."),
        c("guard", "Salim", "سليم", "The guard who patrolled the gallery.", "الحارس الذي يجول المعرض."),
        c("restorer", "Dalia", "داليا", "The restorer who worked on the display stand.", "المرمّمة التي عملت على منصة العرض."),
        c("journalist", "Omar", "عمر", "The journalist who arrived early for the opening.", "الصحفي الذي وصل مبكرًا للافتتاح."),
    ],
    "criminal": "archivist",
    "core": ["curator", "technician"],
    "support": ["guard", "restorer", "journalist"],
    "scripts": {
        "curator": {
            "en": "You locked the display case at 08:35 and deposited your key in a sealed envelope at reception. You answered a visitor call there between 08:39 and 08:48. You may withhold that you argued with the director about the display and considered resigning.",
            "ar": "أغلقت خزانة العرض في الساعة 08:35 وودعت مفتاحك في ظرف مختوم عند الاستقبال. أجبت على اتصال زائر هناك بين 08:39 و08:48. يمكنك إخفاء أنك تجادلت مع المدير بشأن العرض وفكرت في الاستقالة.",
        },
        "technician": {
            "en": "You signed into the west entrance at 08:38 and handed the supervisor your repaired access reader at 08:46. While delivering tools earlier, you noticed the loose hinge pin on the display case. You may withhold that you borrowed a tool from the restorer without asking.",
            "ar": "وقّعت دخولك من المدخل الغربي في الساعة 08:38 وسلّمت المشرف قارئ الباب الذي أصلحته في الساعة 08:46. لاحظت أثناء نقل الأدوات أن مسمار المفصلة في خزانة العرض كان مرتخيًا. يمكنك إخفاء أنك استعرت أداة من المرمّمة دون إذن.",
        },
        "archivist": {
            "en": "You removed the loose hinge pin at 08:42, lifted the lid, took the harbor log and reinserted the pin. You wanted time to correct a catalog entry before the opening. You hid the log inside a hollow display stand and returned the archive trolley at 08:44. Your cover story is that you were at the archive trolley and saw someone near the case.",
            "ar": "أزلت مسمار المفصلة المرتخي في الساعة 08:42 ورفعت الغطاء وأخذت سجل الميناء ثم أعدت المسمار. أردت وقتًا لتصحيح قيد في الفهرس قبل الافتتاح. أخفيت السجل داخل منصة عرض مجوّفة وأعدت عربة الأرشيف في الساعة 08:44. قصتك الغطائية أنك كنت عند عربة الأرشيف ورأيت شخصًا قرب الخزانة.",
        },
        "guard": {
            "en": "You patrolled the gallery at 08:30 and again at 08:50. At 08:44 you saw the archive trolley beside the display case. You may withhold that you left your post for a few minutes to take a personal phone call.",
            "ar": "تجولت في المعرض في الساعة 08:30 ثم في الساعة 08:50. في الساعة 08:44 رأيت عربة الأرشيف بجانب خزانة العرض. يمكنك إخفاء أنك غادرت مركزك لدقائق لتلقي مكالمة شخصية.",
        },
        "restorer": {
            "en": "You worked on the display stand in the workshop and noticed its hollow cavity. You may withhold that you used that cavity to hide your own tools.",
            "ar": "عملت على منصة العرض في الورشة ولاحظت تجويفها. يمكنك إخفاء أنك استخدمت هذا التجويف لإخفاء أدواتك.",
        },
        "journalist": {
            "en": "You arrived at 08:45 for the opening and photographed the gallery. You may withhold that you entered the staff corridor without permission.",
            "ar": "وصلت في الساعة 08:45 للافتتاح والتقطت صور المعرض. يمكنك إخفاء أنك دخلت ممر الموظفين دون إذن.",
        },
    },
    "timeline": [
        entry("08:30", "Nadia unlocks the display case to check the harbor log.", "فتحت نادية خزانة العرض لتفقد سجل الميناء."),
        entry("08:35", "Nadia locks the case and deposits her key in a sealed envelope at reception.", "أغلقت نادية الخزانة وودعت مفتاحها في ظرف مختوم عند الاستقبال."),
        entry("08:38", "Karim signs into the west entrance.", "وقّع كريم دخوله من المدخل الغربي."),
        entry("08:39", "Nadia answers a visitor call at reception until 08:48.", "أجابت نادية على اتصال زائر عند الاستقبال حتى الساعة 08:48."),
        entry("08:42", "Lina removes the loose hinge pin, lifts the lid and takes the harbor log.", "أزالت لينا مسمار المفصلة المرتخي ورفعت الغطاء وأخذت سجل الميناء."),
        entry("08:44", "Lina hides the log inside a hollow display stand and returns the archive trolley.", "أخفت لينا السجل داخل منصة عرض مجوّفة وأعادت عربة الأرشيف."),
        entry("08:50", "Salim finds the case locked and the log missing and calls the opening manager.", "وجد سليم الخزانة مقفلة والسجل مفقودًا فاتصل بمدير الافتتاح."),
    ],
    "solution": {
        "en": "Lina used the loose hinge pin to lift the lid without unlocking the case. The fresh scrape on the pin and the intact key seal show how the case was opened. The gallery camera and the trolley checkout place Lina at the display at 08:42, while the reception and maintenance records account for Nadia and Karim.",
        "ar": "استخدمت لينا مسمار المفصلة المرتخي لرفع الغطاء دون فتح قفل الخزانة. يوضح الخدش الحديث على المسمار وختم المفتاح السليم كيف فُتحت الخزانة. يضع كاميرا المعرض وسجل عربة الأرشيف لينا عند العرض في الساعة 08:42، بينما تُثبت سجلات الاستقبال والصيانة وجود نادية وكريم في مكانين آخرين.",
    },
    "clues": [
        clue("sealed-key", 1, "Public",
             "The lock is intact and the curator's key remains in its sealed reception envelope.",
             "القفل سليم ومفتاح أمينة المتحف ما زال في ظرفه المختوم عند الاستقبال."),
        clue("archive-entry", 1, "Detectives",
             "The archive sign-in sheet shows Lina entered the archive room at 08:40 and left at 08:45, although she said she never left her desk.",
             "يُظهر سجل دخول الأرشيف أن لينا دخلت غرفة الأرشيف في الساعة 08:40 وخرجت في الساعة 08:45، رغم قولها إنها لم تغادر مكتبها."),
        clue("hinge-mark", 2, "Detectives",
             "A fresh scrape crosses the top of the loose hinge pin. With the pin removed, the lid can be lifted from that side.",
             "خدش حديث أعلى مسمار المفصلة المرتخي. بإزالة المسمار يمكن رفع الغطاء من تلك الجهة."),
        clue("old-repair", 2, "Character",
             "Your repair sheet shows that you reported the loose pin before going to the west entrance.",
             "تُظهر ورقة الإصلاح الخاصة بك أنك أبلغت عن المسمار المرتخي قبل ذهابك إلى المدخل الغربي.",
             "technician", ["technician"]),
        clue("director-argument", 2, "Character",
             "Your private note records the argument with the director about the display. It explains your mood, not the theft.",
             "تسجل ملاحظتك الخاصة الجدال مع المدير بشأن العرض. تفسر مزاجك لا السرقة.",
             "curator", ["curator"]),
        clue("trolley-record", 3, "Public",
             "The gallery camera shows the archive trolley beside the case at 08:42. The checkout record shows Lina had it then. Reception and maintenance records place Nadia and Karim elsewhere.",
             "تُظهر كاميرا المعرض عربة الأرشيف بجانب الخزانة في الساعة 08:42. يُظهر سجل الإعارة أن لينا كانت تملكها حينها. تضع سجلات الاستقبال والصيانة نادية وكريم في مكانين آخرين."),
        clue("guard-route", 1, "Character",
             "Your patrol log shows you were at the west gallery at 08:42, not in the display room.",
             "يُظهر سجل جولتك أنك كنت في المعرض الغربي في الساعة 08:42 لا في غرفة العرض.",
             "guard", ["guard"]),
        clue("phone-call", 3, "Detectives",
             "The guard's phone record shows a six-minute call at 08:43, which explains the gap in his patrol.",
             "يُظهر سجل هاتف الحارس مكالمة لمدة ست دقائق في الساعة 08:43، ما يفسر الفجوة في جولته.",
             None, ["guard"]),
        clue("stand-cavity", 2, "Detectives",
             "The restorer's workshop note mentions the hollow display stand. A fresh scratch inside matches the frame of the harbor log.",
             "تذكر ملاحظة ورشة المرمّمة منصة العرض المجوّفة. يطابق خدش حديث داخلها إطار سجل الميناء.",
             None, ["restorer"]),
        clue("photo-timestamp", 3, "Character",
             "Your camera timestamps show the case empty at 08:47, after the trolley passed.",
             "تُظهر أوقات كاميرتك أن الخزانة كانت فارغة في الساعة 08:47 بعد مرور العربة.",
             "journalist", ["journalist"]),
    ],
})


# ---------------------------------------------------------------------------
# Family 2 - The Silent Observatory
# ---------------------------------------------------------------------------
FAMILIES.append({
    "key": "silent-observatory",
    "title": {"en": "The Silent Observatory", "ar": "مرصد الصمت"},
    "briefing": {
        "en": "A glass photographic plate of a rare comet disappeared from the observatory's fireproof vault on the night of a public viewing. The vault's two locks were intact. Several people were inside the building between the last inspection and the discovery.",
        "ar": "اختفى لوح زجاجي نادر لمذنب من خزنة المرصد المقاومة للحريق في ليلة مشاهدة عامة. كان قفلا الخزنة سليمين. كان عدة أشخاص داخل المبنى بين آخر تفقّد واكتشاف الاختفاء.",
    },
    "characters": [
        c("astronomer", "Dr. Farid", "د. فريد", "The lead astronomer who owns the plate.", "عالم الفلك الرئيسي مالك اللوح."),
        c("student", "Nour", "نور", "The graduate student who cataloged the plate.", "الطالبة الدراسية العليا التي فهرست اللوح."),
        c("caretaker", "Boutros", "بطرس", "The caretaker who locks the dome.", "القيم الذي يقفل القبة."),
        c("electrician", "Hassan", "حسن", "The electrician repairing the dome lights.", "الكهربائي الذي يصلح إنارة القبة."),
        c("journalist", "Salma", "سلمى", "The science journalist visiting for the night.", "الصحفية العلمية الزائرة في تلك الليلة."),
        c("director", "Youssef", "يوسف", "The observatory director who planned the event.", "مدير المرصد الذي نظّم الحدث."),
    ],
    "criminal": "student",
    "core": ["astronomer", "caretaker"],
    "support": ["electrician", "journalist", "director"],
    "scripts": {
        "astronomer": {
            "en": "You opened the vault at 20:30 to inspect the plate and locked it again at 20:40. You were in the control room until 21:30. You may withhold that you had promised the plate to a rival observatory and delayed announcing it.",
            "ar": "فتحت الخزنة في الساعة 20:30 لتفقد اللوح وأعدت قفلها في الساعة 20:40. بقيت في غرفة التحكم حتى الساعة 21:30. يمكنك إخفاء أنك وعدت بعرض اللوح على مرصد منافس وأجّل الإعلان عنه.",
        },
        "student": {
            "en": "You left the calibration room at 21:05, opened the old service hatch behind the vault at 21:10, reached in and took the plate. You wanted to re-scan it privately because your calibration data was wrong. You hid it inside the dome insulation at 21:15. Your cover story is that you were in the calibration room all evening.",
            "ar": "غادرت غرفة المعايرة في الساعة 21:05 وفتحت الفتحة الخدمية القديمة خلف الخزنة في الساعة 21:10 ومدّت يدك وأخذت اللوح. أردت إعادة مسحه على انفراد لأن بيانات معايرتك كانت خاطئة. أخفيته داخل عزل القبة في الساعة 21:15. قصتك الغطائية أنك بقيت في غرفة المعايرة طوال المساء.",
        },
        "caretaker": {
            "en": "You locked the dome at 20:45 and checked the service corridor at 20:50. You may withhold that you lent your master key to the electrician and did not record it.",
            "ar": "أغلقت القبة في الساعة 20:45 وفحصت ممر الخدمة في الساعة 20:50. يمكنك إخفاء أنك أعرت مفتاحك الرئيسي للكهربائي ولم تسجل ذلك.",
        },
        "electrician": {
            "en": "You rewired the dome lights and uncovered the old service hatch at 20:50. You may withhold that you left the hatch cover loose.",
            "ar": "أعدت تمديد كهرباء إنارة القبة وكشفت الفتحة الخدمية القديمة في الساعة 20:50. يمكنك إخفاء أنك تركت غطاء الفتحة مرتخيًا.",
        },
        "journalist": {
            "en": "You interviewed the director at the entrance between 21:00 and 21:20. You may withhold that you had a press pass to the vault but never used it.",
            "ar": "قابلت المدير عند المدخل بين 21:00 و21:20. يمكنك إخفاء أنك كنت تملك تصريحًا صحفيًا للخزنة لكنك لم تستخدمه.",
        },
        "director": {
            "en": "You greeted guests at the entrance from 21:00 until 21:30. You may withhold that you had argued with Dr. Farid about who owned the plate.",
            "ar": "استقبلت الضيوف عند المدخل من 21:00 حتى 21:30. يمكنك إخفاء أنك تجادلت مع د. فريد حول ملكية اللوح.",
        },
    },
    "timeline": [
        entry("20:30", "Dr. Farid opens the vault and inspects the comet plate.", "فتح د. فريد الخزنة وفحص لوح المذنب."),
        entry("20:40", "Dr. Farid locks the vault and returns to the control room.", "أغلق د. فريد الخزنة وعاد إلى غرفة التحكم."),
        entry("20:45", "Boutros locks the dome and checks the service corridor.", "أغلق بطرس القبة وفحص ممر الخدمة."),
        entry("20:50", "Hassan uncovers the old service hatch while rewiring the dome lights.", "كشف حسن الفتحة الخدمية القديمة أثناء تمديد كهرباء إنارة القبة."),
        entry("21:05", "Nour leaves the calibration room and walks to the service corridor.", "غادرت نور غرفة المعايرة ومشت إلى ممر الخدمة."),
        entry("21:10", "Nour opens the hatch, reaches into the vault and takes the plate.", "فتحت نور الفتحة ومدّت يدها إلى الخزنة وأخذت اللوح."),
        entry("21:15", "Nour hides the plate inside the dome insulation and returns to the calibration room.", "أخفت نور اللوح داخل عزل القبة وعادت إلى غرفة المعايرة."),
        entry("21:30", "Dr. Farid opens the vault and finds the plate missing.", "فتح د. فريد الخزنة ووجد اللوح مفقودًا."),
    ],
    "solution": {
        "en": "Nour used the old service hatch that Hassan had uncovered. Her calibration notebook records the plate's serial number at 21:12, and a dark-green fiber from her jacket was caught on the hatch. The hatch was the only opening that bypassed both locks; Farid, Boutros, Hassan, Salma and Youssef were elsewhere.",
        "ar": "استخدمت نور الفتحة الخدمية القديمة التي كشفها حسن. يسجل دفتر معايرتها الرقم التسلسلي للوح في الساعة 21:12، وعلقت على الفتحة ألياف خضراء داكنة من سترتها. كانت الفتحة الممر الوحيد الذي تجاوز القفلين؛ وكان فريد وبطرس وحسن وسلمى ويوسف في أماكن أخرى.",
    },
    "clues": [
        clue("sealed-locks", 1, "Public",
             "Both vault locks are intact. No key or combination was used to open the vault.",
             "قفلا الخزنة سليمين. لم يُستخدم مفتاح أو رمز لفتح الخزنة."),
        clue("dome-log", 1, "Character",
             "Your log shows you locked the dome at 20:45 and checked the service corridor at 20:50.",
             "يُظهر سجلك أنك أغلقت القبة في الساعة 20:45 وفحصت ممر الخدمة في الساعة 20:50.",
             "caretaker", ["caretaker"]),
        clue("service-hatch", 2, "Detectives",
             "The old service hatch behind the vault is uncovered. Its cover has a fresh scratch and the insulation around it is torn.",
             "الفتحة الخدمية القديمة خلف الخزنة مكشوفة. على غطائها خدش حديث والعزل حولها ممزق."),
        clue("wiring-note", 2, "Character",
             "Your work order says you uncovered the service hatch at 20:50.",
             "تذكر أمر عملك أنك كشفت الفتحة الخدمية في الساعة 20:50.",
             "electrician", ["electrician"]),
        clue("jacket-fiber", 2, "Detectives",
             "A dark-green fiber caught on the hatch matches the student's jacket.",
             "ألياف خضراء داكنة علقت بالفتحة تطابق سترة الطالبة."),
        clue("serial-note", 3, "Public",
             "The student's calibration notebook has the plate's serial number written at 21:12, before the theft was discovered.",
             "دفتر معايرة الطالبة يحمل الرقم التسلسلي للوح مكتوبًا في الساعة 21:12 قبل اكتشاف السرقة."),
        clue("insulation-tear", 3, "Character",
             "Your jacket cuff is torn. A matching green thread was found inside the dome insulation.",
             "كم سترتك ممزق. عُثر على خيط أخضر مطابق داخل عزل القبة.",
             "student", ["student"]),
        clue("master-key", 3, "Detectives",
             "The caretaker's master key was with the electrician from 20:45 to 21:00, but the vault's key lock was not used.",
             "كان المفتاح الرئيسي للقيم لدى الكهربائي من 20:45 إلى 21:00، لكن قفل المفتاح في الخزنة لم يُستخدم.",
             None, ["caretaker", "electrician"]),
        clue("press-pass", 2, "Character",
             "Your press pass was signed by the director at 20:55 and places you at the entrance.",
             "وقع المدير تصريحك الصحفي في الساعة 20:55 ويضعك عند المدخل.",
             "journalist", ["journalist"]),
        clue("ownership-argument", 2, "Character",
             "Your email about the rival observatory shows a motive, but the vault's locks were never opened.",
             "رسالتك حول المرصد المنافس تُظهر دافعًا، لكن قفل الخزنة لم يُفتح قط.",
             "astronomer", ["astronomer"]),
        clue("guest-list", 1, "Public",
             "The guest list and director's schedule place Salma and Youssef at the entrance from 21:00.",
             "قائمة الضيوف وجدول المدير يضعان سلمى ويوسف عند المدخل من الساعة 21:00.",
             None, ["journalist", "director"]),
    ],
})


# ---------------------------------------------------------------------------
# Family 3 - The Last Ferry
# ---------------------------------------------------------------------------
FAMILIES.append({
    "key": "last-ferry",
    "title": {"en": "The Last Ferry", "ar": "العبّارة الأخيرة"},
    "briefing": {
        "en": "On the last river crossing of the night, a small bronze idol and its sealed cargo manifest disappeared from the purser's safe. The safe showed no forced entry. Several people were aboard between departure and the discovery.",
        "ar": "في آخر عبور نهري ليلي، اختفى تمثال برونزي صغير وسجل شحن مختوم من خزنة أمين الصندوق. لم تُظهر الخزنة أي أثر لكسر. كان عدة أشخاص على متن العبّارة بين المغادرة والاكتشاف.",
    },
    "characters": [
        c("captain", "Captain Adel", "الكابتن عادل", "The captain of the ferry.", "قبطان العبّارة."),
        c("deckhand", "Rami", "رامي", "The deckhand who secured the cargo.", "البحّار الذي ثبّت الشحن."),
        c("clerk", "Samira", "سميرة", "The ticket clerk who kept the safe key.", "موظفة التذاكر التي تحتفظ بمفتاح الخزنة."),
        c("engineer", "Fouad", "فؤاد", "The engineer who repaired the engine.", "المهندس الذي أصلح المحرك."),
        c("passenger", "Layla", "ليلى", "The passenger traveling with an antique case.", "المسافرة التي تحمل حقيبة تحف."),
        c("inspector", "Tarek", "طارق", "The port inspector who boarded mid-river.", "مفتش الميناء الذي صعد في منتصف النهر."),
    ],
    "criminal": "clerk",
    "core": ["captain", "deckhand"],
    "support": ["engineer", "passenger", "inspector"],
    "scripts": {
        "captain": {
            "en": "You were on the bridge from 21:00 until 21:45. You may withhold that you knew the idol was uninsured.",
            "ar": "كنت على الجسر من 21:00 حتى 21:45. يمكنك إخفاء أنك كنت تعلم أن التمثال غير مؤمّن.",
        },
        "deckhand": {
            "en": "You secured the cargo on the car deck between 21:05 and 21:20. At 21:25 you saw the clerk near the life jackets. You may withhold that you left the cargo door unlocked.",
            "ar": "ثبّتت الشحن على سطح السيارات بين 21:05 و21:20. في الساعة 21:25 رأيت الموظفة قرب سترات النجاة. يمكنك إخفاء أنك تركت باب الشحن غير مقفل.",
        },
        "clerk": {
            "en": "You opened the safe with your key at 21:25, took the bronze idol, hid it in life jacket locker 7 and altered the manifest with a fresh erasure. Your cover story is that you were at the ticket desk and saw a passenger near the safe.",
            "ar": "فتحت الخزنة بمفتاحك في الساعة 21:25 وأخذت التمثال البرونزي وأخفيته في خزانة سترات النجاة رقم 7 وحرّفت السجل بمحوة حديثة. قصتك الغطائية أنك كنت عند مكتب التذاكر ورأيت مسافرًا قرب الخزنة.",
        },
        "engineer": {
            "en": "You were in the engine room from 21:10 to 21:40. You may withhold that you borrowed the clerk's spare key once and returned it.",
            "ar": "كنت في غرفة المحرك من 21:10 إلى 21:40. يمكنك إخفاء أنك استعرت المفتاح الاحتياطي للموظفة مرة وأعدته.",
        },
        "passenger": {
            "en": "You were seasick in your cabin from 21:15 to 21:40. You may withhold that your antique case was empty and that you were carrying a replica.",
            "ar": "كنت مريضة بدوار البحر في مقصورتك من 21:15 إلى 21:40. يمكنك إخفاء أن حقيبة تحفك كانت فارغة وأنك كنت تحملين نسخة مقلدة.",
        },
        "inspector": {
            "en": "You boarded at 21:20 and checked passports at the desk. You may withhold that you were late because you were investigating the passenger.",
            "ar": "صعدت في الساعة 21:20 وفحصت جوازات السفر عند المكتب. يمكنك إخفاء أنك تأخرت لأنك كنت تحقق في أمر المسافرة.",
        },
    },
    "timeline": [
        entry("21:00", "The ferry departs and Samira locks the safe with the manifest and the idol.", "تغادر العبّارة وتقفل سميرة الخزنة بالسجل والتمثال."),
        entry("21:05", "Rami secures the cargo on the car deck.", "يثبّت رامي الشحن على سطح السيارات."),
        entry("21:10", "Fouad begins the engine repair.", "يبدأ فؤاد إصلاح المحرك."),
        entry("21:15", "Layla goes to her cabin feeling seasick.", "تذهب ليلى إلى مقصورتها بسبب دوار البحر."),
        entry("21:20", "Inspector Tarek boards at the mid-river stop and checks passports.", "يصعد المفتش طارق عند محطة منتصف النهر ويفحص الجوازات."),
        entry("21:25", "Samira opens the safe with her key, takes the idol and hides it in locker 7.", "تفتح سميرة الخزنة بمفتاحها وتأخذ التمثال وتخفيه في الخزانة رقم 7."),
        entry("21:30", "Samira alters the manifest with a fresh erasure and relocks the safe.", "تحرّف سميرة السجل بمحوة حديثة وتعيد قفل الخزنة."),
        entry("21:45", "Captain Adel opens the safe for the port check and finds the idol missing.", "يفتح الكابتن عادل الخزنة لفحص الميناء ويجد التمثال مفقودًا."),
    ],
    "solution": {
        "en": "The safe was opened with Samira's key; there was no forced entry. Her ledger has a fresh erasure, and life jacket locker 7 contains bronze residue and a scrap of the manifest's red ribbon. The captain was on the bridge, Rami on the car deck, Fouad in the engine room, Layla in her cabin and Tarek at the passport desk.",
        "ar": "فُتحت الخزنة بمفتاح سميرة ولم يكن هناك كسر. في دفترها محو حديث، وتحتوي خزانة سترات النجاة رقم 7 على بقايا برونزية وقصاصة من الشريط الأحمر للسجل. كان القبطان على الجسر، ورامي على سطح السيارات، وفؤاد في غرفة المحرك، وليلى في مقصورتها، وطارق عند مكتب الجوازات.",
    },
    "clues": [
        clue("safe-no-force", 1, "Public",
             "The safe shows no forced entry. The lock is intact.",
             "لا تُظهر الخزنة أي أثر لكسر. القفل سليم."),
        clue("bridge-log", 1, "Public",
             "The bridge log shows the captain on the bridge from 21:00.",
             "يُظهر سجل الجسر أن القبطان كان على الجسر من الساعة 21:00.",
             None, ["captain"]),
        clue("key-log", 2, "Detectives",
             "The safe key log shows the clerk's key was used at 21:25, although she reported being at the ticket desk.",
             "يُظهر سجل مفاتيح الخزنة أن مفتاح الموظفة استُخدم في الساعة 21:25 رغم قولها إنها كانت عند مكتب التذاكر."),
        clue("locker-residue", 2, "Detectives",
             "Life jacket locker 7 contains bronze residue and a scrap of the manifest's red ribbon.",
             "تحتوي خزانة سترات النجاة رقم 7 على بقايا برونزية وقصاصة من الشريط الأحمر للسجل."),
        clue("ledger-erasure", 3, "Public",
             "The manifest ledger has a fresh erasure and a rewritten line.",
             "في سجل الشحن محو حديث وسطر مُعاد كتابته."),
        clue("cargo-door", 2, "Character",
             "Your checklist shows you left the cargo door unlocked at 21:20.",
             "تُظهر قائمتك أنك تركت باب الشحن غير مقفل في الساعة 21:20.",
             "deckhand", ["deckhand"]),
        clue("engine-room-log", 1, "Character",
             "The engine room log shows you inside from 21:10 to 21:40.",
             "يُظهر سجل غرفة المحرك أنك كنت بالداخل من 21:10 إلى 21:40.",
             "engineer", ["engineer"]),
        clue("cabin-record", 1, "Character",
             "The cabin steward's note says you were seasick from 21:15.",
             "تذكر ملاحظة مضيف المقصورة أنك كنت مريضة بدوار البحر من الساعة 21:15.",
             "passenger", ["passenger"]),
        clue("passport-desk", 1, "Character",
             "Your passport log shows you at the desk from 21:20.",
             "يُظهر سجل الجوازات أنك كنت عند المكتب من الساعة 21:20.",
             "inspector", ["inspector"]),
        clue("spare-key", 2, "Character",
             "Your spare key was returned by the engineer at 21:00, although you claimed it was lost.",
             "أعاد المهندس مفتاحك الاحتياطي في الساعة 21:00 رغم قولك إنه مفقود.",
             "clerk", ["clerk"]),
        clue("insurance-email", 3, "Character",
             "Your email about the uninsured idol shows a motive, but the safe was opened with the clerk's key.",
             "رسالتك حول التمثال غير المؤمّن تُظهر دافعًا، لكن الخزنة فُتحت بمفتاح الموظفة.",
             "captain", ["captain"]),
        clue("replica-case", 3, "Character",
             "Your antique case contains a replica, not the missing idol.",
             "تحتوي حقيبة تحفك على نسخة مقلدة لا التمثال المفقود.",
             "passenger", ["passenger"]),
    ],
})


# ---------------------------------------------------------------------------
# Family 4 - The Gallery Mask
# ---------------------------------------------------------------------------
FAMILIES.append({
    "key": "gallery-mask",
    "title": {"en": "The Gallery Mask", "ar": "قناع المعرض"},
    "briefing": {
        "en": "At a night preview, a bronze ceremonial mask was swapped for a plaster copy. The display case was locked and showed no forced entry. Several people were in the gallery between the last cleaning and the unveiling.",
        "ar": "في معاينة ليلية، استُبدل قناع احتفالي برونزي بنسخة جبسية. كانت خزانة العرض مقفلة ولم تُظهر أي أثر لكسر. كان عدة أشخاص في المعرض بين آخر تنظيف وكشف القناع.",
    },
    "characters": [
        c("curator", "Yasmine", "ياسمين", "The curator who arranged the display.", "أمينة المعرض التي نظّمت العرض."),
        c("restorer", "Khalil", "خليل", "The restorer who cleaned the mask.", "المرمّم الذي نظّف القناع."),
        c("guard", "Mustafa", "مصطفى", "The guard at the gallery door.", "الحارس عند باب المعرض."),
        c("courier", "Nadine", "نادين", "The courier who delivered the mask.", "المرسلة التي سلّمت القناع."),
        c("critic", "Antoine", "أنطوان", "The art critic attending the preview.", "الناقد الفني الحاضر في المعاينة."),
        c("owner", "Farida", "فريدة", "The mask's owner.", "مالكة القناع."),
    ],
    "criminal": "restorer",
    "core": ["curator", "guard"],
    "support": ["courier", "critic", "owner"],
    "scripts": {
        "curator": {
            "en": "You began the preview lecture at 18:10 and stayed on stage until 18:45. You may withhold that you had insured the mask for less than its value.",
            "ar": "بدأت محاضرة المعاينة في الساعة 18:10 وبقيت على المسرح حتى 18:45. يمكنك إخفاء أنك أمنت القناع بقيمة أقل من قيمته.",
        },
        "restorer": {
            "en": "You damaged the mask during cleaning and made a plaster copy. At 18:25 you opened the case with your restorer's key, swapped the mask and hid the original in the cleaning crate. Your cover story is that you locked the case at 18:30 and saw the courier near it.",
            "ar": "أتلف القناع أثناء التنظيف وصنعت نسخة جبسية. في الساعة 18:25 فتحت الخزانة بمفتاح المرمّم واستبدلت القناع وأخفيت الأصل في صندوق التنظيف. قصتك الغطائية أنك أغلقت الخزانة في الساعة 18:30 ورأيت المرسلة قربها.",
        },
        "guard": {
            "en": "You opened the door for guests and checked badges from 18:15 until 18:45. You may withhold that you let one guest in without a badge.",
            "ar": "فتحت الباب للضيوف وفحصت الشارات من 18:15 حتى 18:45. يمكنك إخفاء أنك أدخلت ضيفًا دون شارة.",
        },
        "courier": {
            "en": "You delivered the last crate at 18:20 and left the gallery. You may withhold that you kept a spare display key.",
            "ar": "سلّمت آخر صندوق في الساعة 18:20 وغادرت المعرض. يمكنك إخفاء أنك احتفظت بمفتاح عرض احتياطي.",
        },
        "critic": {
            "en": "You sat in the main hall from 18:10 until 18:45. You may withhold that you had written a negative review of the exhibition.",
            "ar": "جلست في القاعة الرئيسية من 18:10 حتى 18:45. يمكنك إخفاء أنك كتبت مراجعة سلبية للمعرض.",
        },
        "owner": {
            "en": "You were on stage with the curator from 18:10 until 18:45. You may withhold that you planned to sell the mask privately.",
            "ar": "كنت على المسرح مع أمينة المعرض من 18:10 حتى 18:45. يمكنك إخفاء أنك خططت لبيع القناع بشكل خاص.",
        },
    },
    "timeline": [
        entry("18:00", "Khalil removes the mask from its case for a final cleaning.", "أزال خليل القناع من الخزانة لتنظيفه النهائي."),
        entry("18:10", "Yasmine begins the preview lecture in the main hall.", "بدأت ياسمين محاضرة المعاينة في القاعة الرئيسية."),
        entry("18:15", "Mustafa opens the door for guests and checks badges.", "فتح مصطفى الباب للضيوف وفحص الشارات."),
        entry("18:20", "Nadine delivers the last crate and leaves.", "سلّمت نادين آخر صندوق وغادرت."),
        entry("18:25", "Khalil swaps the mask for a plaster copy and puts the original in the cleaning crate.", "استبدل خليل القناع بنسخة جبسية ووضع الأصل في صندوق التنظيف."),
        entry("18:30", "Khalil locks the case and joins the lecture.", "أغلق خليل الخزانة وانضم إلى المحاضرة."),
        entry("18:45", "Farida unveils the mask and notices the color is wrong.", "كشفت فريدة القناع ولاحظت أن اللون خاطئ."),
    ],
    "solution": {
        "en": "Khalil used his restorer's key to open the case. The plaster copy has a fresh mold seam and a lighter weight, and the cleaning crate contains bronze dust and a patina fragment matching the original. Yasmine was lecturing, Mustafa was at the door, Nadine had left, Antoine was in the main hall and Farida was on stage.",
        "ar": "استخدم خليل مفتاح المرمّم لفتح الخزانة. في النسخة الجبسية خط صبّ حديث ووزن أخف، ويحتوي صندوق التنظيف على غبار برونزي وشظية طلاء تطابق الأصل. كانت ياسمين تلقي المحاضرة، ومصطفى عند الباب، ونادين قد غادرت، وأنطوان في القاعة الرئيسية، وفريدة على المسرح.",
    },
    "clues": [
        clue("case-lock", 1, "Public",
             "The display case shows no forced entry. The restorer's key was used.",
             "لا تُظهر خزانة العرض أي أثر لكسر. استُخدم مفتاح المرمّم."),
        clue("door-log", 1, "Character",
             "Your log shows you at the door from 18:15.",
             "يُظهر سجلك أنك كنت عند الباب من الساعة 18:15.",
             "guard", ["guard"]),
        clue("lecture-notes", 1, "Character",
             "Your lecture notes show you on stage from 18:10 to 18:45.",
             "تُظهر ملاحظات محاضرتك أنك كنت على المسرح من 18:10 إلى 18:45.",
             "curator", ["curator"]),
        clue("courier-receipt", 1, "Public",
             "The courier's delivery receipt shows she left at 18:20.",
             "يُظهر إيصال التسليم أن المرسلة غادرت في الساعة 18:20.",
             None, ["courier"]),
        clue("mold-seam", 2, "Detectives",
             "The plaster copy has a fresh mold seam and weighs less than the bronze original.",
             "في النسخة الجبسية خط صبّ حديث وتزن أقل من الأصل البرونزي."),
        clue("restorer-key", 2, "Character",
             "Your key log shows use at 18:25.",
             "يُظهر سجل مفاتيحك استخدامًا في الساعة 18:25.",
             "restorer", ["restorer"]),
        clue("review-draft", 2, "Character",
             "Your draft review shows a motive, but the case was opened with the restorer's key.",
             "مسودة مراجعتك تُظهر دافعًا، لكن الخزانة فُتحت بمفتاح المرمّم.",
             "critic", ["critic"]),
        clue("sale-email", 2, "Character",
             "Your email about a private sale shows a motive, but the case was opened with the restorer's key.",
             "رسالتك حول بيع خاص تُظهر دافعًا، لكن الخزانة فُتحت بمفتاح المرمّم.",
             "owner", ["owner"]),
        clue("bronze-dust", 3, "Public",
             "The cleaning crate contains bronze dust and a patina fragment matching the original.",
             "يحتوي صندوق التنظيف على غبار برونزي وشظية طلاء تطابق الأصل."),
        clue("spare-display-key", 3, "Detectives",
             "The courier kept a spare display key, but the lock shows the restorer's key was used.",
             "احتفظت المرسلة بمفتاح عرض احتياطي، لكن القفل يُظهر أن مفتاح المرمّم هو الذي استُخدم.",
             None, ["courier"]),
    ],
})


# ---------------------------------------------------------------------------
# Family 5 - The Midnight Train
# ---------------------------------------------------------------------------
FAMILIES.append({
    "key": "midnight-train",
    "title": {"en": "The Midnight Train", "ar": "قطار منتصف الليل"},
    "briefing": {
        "en": "On the night train's sleeping car, a rare violin bow disappeared from a locked briefcase in compartment 4. The compartment lock showed no forced entry. Several people were aboard between departure and the discovery.",
        "ar": "في عربة النوم في قطار ليلي، اختفى قوس كمان نادر من حقيبة مقفلة في المقصورة رقم 4. لم يُظهر قفل المقصورة أي أثر لكسر. كان عدة أشخاص على متن القطار بين المغادرة والاكتشاف.",
    },
    "characters": [
        c("conductor", "Hani", "هاني", "The conductor of the sleeping car.", "مفتش عربة النوم."),
        c("porter", "Saeed", "سعيد", "The porter who made the beds.", "النادل الذي رتّب الأسرّة."),
        c("passenger", "Mariam", "مريم", "The passenger in compartment 4.", "المسافرة في المقصورة رقم 4."),
        c("chef", "Ziad", "زياد", "The chef in the dining car.", "الطاهي في عربة الطعام."),
        c("engineer", "Nabil", "نبيل", "The train engineer.", "مهندس القطار."),
        c("customs", "Rania", "رانيا", "The customs officer who boarded at the border.", "موظفة الجمارك التي صعدت عند الحدود."),
    ],
    "criminal": "porter",
    "core": ["conductor", "passenger"],
    "support": ["chef", "engineer", "customs"],
    "scripts": {
        "conductor": {
            "en": "You checked tickets in the sleeping car between 22:15 and 22:30. You may withhold that you knew the passenger was carrying a valuable bow.",
            "ar": "فحصت التذاكر في عربة النوم بين 22:15 و22:30. يمكنك إخفاء أنك كنت تعلم أن المسافرة تحمل قوسًا ثمينًا.",
        },
        "porter": {
            "en": "At 22:20 you opened compartment 4 with your master key, took the violin bow from the briefcase, hid it in the linen closet and locked the compartment. Your cover story is that you made the beds and left, and that you saw the customs officer near compartment 4.",
            "ar": "في الساعة 22:20 فتحت المقصورة رقم 4 بمفتاحك الرئيسي وأخذت قوس الكمان من الحقيبة وأخفيته في خزانة البياضات وأغلقت المقصورة. قصتك الغطائية أنك رتبت الأسرّة وغادرت، وأنك رأيت موظفة الجمارك قرب المقصورة رقم 4.",
        },
        "passenger": {
            "en": "You were in the dining car from 22:10 to 22:40. You may withhold that the briefcase contained a replica bow, not the real one.",
            "ar": "كنت في عربة الطعام من 22:10 إلى 22:40. يمكنك إخفاء أن الحقيبة كانت تحتوي على قوس مقلد لا الأصل.",
        },
        "chef": {
            "en": "You served dinner in the dining car from 22:05 to 22:45. You may withhold that you had argued with the porter about the linen schedule.",
            "ar": "قدّمت العشاء في عربة الطعام من 22:05 إلى 22:45. يمكنك إخفاء أنك تجادلت مع النادل حول جدول البياضات.",
        },
        "engineer": {
            "en": "You were in the cab from 22:00 to 22:45. You may withhold that you left the cab door unlocked at the border.",
            "ar": "كنت في مقصورة القيادة من 22:00 إلى 22:45. يمكنك إخفاء أنك تركت باب المقصورة غير مقفل عند الحدود.",
        },
        "customs": {
            "en": "You boarded at 22:35 and checked passports in the corridor. You may withhold that you were late because you were investigating a smuggling tip.",
            "ar": "صعدت في الساعة 22:35 وفحصت الجوازات في الممر. يمكنك إخفاء أنك تأخرت لأنك كنت تحققين في بلاغ تهريب.",
        },
    },
    "timeline": [
        entry("22:00", "The train departs the border station.", "يغادر القطار محطة الحدود."),
        entry("22:05", "Saeed makes the beds in compartments 3, 4 and 5.", "يرتّب سعيد الأسرّة في المقصورات 3 و4 و5."),
        entry("22:10", "Mariam goes to the dining car.", "تذهب مريم إلى عربة الطعام."),
        entry("22:15", "Hani checks tickets in the sleeping car.", "يفحص هاني التذاكر في عربة النوم."),
        entry("22:20", "Saeed opens compartment 4 with his master key, takes the violin bow, hides it in the linen closet and locks the compartment.", "يفتح سعيد المقصورة رقم 4 بمفتاحه الرئيسي ويأخذ قوس الكمان ويخفيه في خزانة البياضات ويغلق المقصورة."),
        entry("22:25", "Ziad serves dinner in the dining car.", "يقدّم زياد العشاء في عربة الطعام."),
        entry("22:30", "Nabil is in the cab with the co-driver.", "يكون نبيل في مقصورة القيادة مع السائق المساعد."),
        entry("22:35", "Rania boards at the border and checks passports in the corridor.", "تصعد رانيا عند الحدود وتفحص الجوازات في الممر."),
        entry("22:45", "Mariam returns and finds the briefcase empty.", "تعود مريم وتجد الحقيبة فارغة."),
    ],
    "solution": {
        "en": "The compartment lock was not forced. Saeed's master key was used at 22:20, a rosin stain on his glove matches the bow, and the linen closet has a fresh rosin smear. Hani was checking tickets, Mariam was in the dining car, Ziad was serving dinner, Nabil was in the cab and Rania was at the border desk.",
        "ar": "لم يُكسر قفل المقصورة. استُخدم المفتاح الرئيسي لسعيد في الساعة 22:20، وبقع الشمع على قفازه تطابق القوس، وفي خزانة البياضات آثار شمع حديثة. كان هاني يفحص التذاكر، ومريم في عربة الطعام، وزياد يقدّم العشاء، ونبيل في مقصورة القيادة، ورانيا عند مكتب الحدود.",
    },
    "clues": [
        clue("compartment-lock", 1, "Public",
             "The compartment lock shows no forced entry.",
             "لا يُظهر قفل المقصورة أي أثر لكسر."),
        clue("bed-schedule", 1, "Character",
             "Your schedule shows you made beds 3-5 at 22:05.",
             "يُظهر جدولك أنك رتّبت الأسرّة 3-5 في الساعة 22:05.",
             "porter", ["porter"]),
        clue("dining-receipt", 1, "Character",
             "Your dining car receipt shows you ordered at 22:10.",
             "يُظهر إيصال عربة الطعام أنك طلبت في الساعة 22:10.",
             "passenger", ["passenger"]),
        clue("ticket-log", 1, "Character",
             "Your ticket log shows you in the corridor from 22:15 to 22:30.",
             "يُظهر سجل تذاكرك أنك كنت في الممر من 22:15 إلى 22:30.",
             "conductor", ["conductor"]),
        clue("cab-log", 1, "Public",
             "The cab log shows the engineer in the cab from 22:00 to 22:45.",
             "يُظهر سجل مقصورة القيادة أن المهندس كان فيها من 22:00 إلى 22:45.",
             None, ["engineer"]),
        clue("master-key-log", 2, "Detectives",
             "The porter's master key log shows use at 22:20.",
             "يُظهر سجل المفتاح الرئيسي للنادل استخدامًا في الساعة 22:20."),
        clue("linen-smear", 2, "Detectives",
             "The linen closet has a fresh rosin smear on the shelf.",
             "في خزانة البياضات آثار شمع حديثة على الرف."),
        clue("dinner-service", 2, "Character",
             "The dining car order shows you serving from 22:05 to 22:45.",
             "يُظهر طلب عربة الطعام أنك كنت تقدّم من 22:05 إلى 22:45.",
             "chef", ["chef"]),
        clue("border-desk", 2, "Character",
             "Your passport log shows you at the border desk at 22:35.",
             "يُظهر سجل جوازاتك أنك كنت عند مكتب الحدود في الساعة 22:35.",
             "customs", ["customs"]),
        clue("rosin-glove", 3, "Public",
             "The porter's glove has a rosin stain matching the bow.",
             "على قفاز النادل بقعة شمع تطابق القوس."),
        clue("replica-bow", 3, "Character",
             "The remaining bow in the briefcase is a replica; the real bow was the one taken.",
             "القوس المتبقي في الحقيبة مقلد؛ والقوس الحقيقي هو الذي أُخذ.",
             "passenger", ["passenger"]),
    ],
})


# ---------------------------------------------------------------------------
# Variant generation
# ---------------------------------------------------------------------------
SUSPECT_COUNT = {4: 3, 5: 4, 6: 4, 7: 5, 8: 6}
LANGUAGES = ("en", "ar")


def build_variant(family: dict, player_count: int, language: str) -> dict:
    order = [family["criminal"], *family["core"], *family["support"]]
    subset = order[: SUSPECT_COUNT[player_count]]
    subset_set = set(subset)

    by_key = {character["key"]: character for character in family["characters"]}
    characters = [
        {
            "key": key,
            "name": by_key[key]["name"][language],
            "roleDescription": by_key[key]["role"][language],
        }
        for key in subset
    ]

    scripts = {key: family["scripts"][key][language] for key in subset}

    clues = []
    seen = set()
    for item in family["clues"]:
        requires = set(item["requires"])
        if item["character"] is not None:
            requires.add(item["character"])
        if not requires.issubset(subset_set):
            continue
        if item["key"] in seen:
            raise ValueError(f"Duplicate clue key {item['key']} in {family['key']}")
        seen.add(item["key"])
        clue_object = {
            "key": item["key"],
            "round": item["round"],
            "audience": item["audience"],
            "body": item["body"][language],
        }
        if item["audience"] == "Character":
            clue_object["characterKey"] = item["character"]
        clues.append(clue_object)

    for round_ in (1, 2, 3):
        if not any(clue_object["round"] == round_ for clue_object in clues):
            raise ValueError(
                f"{family['key']} {player_count}-{language} has no clue for round {round_}")

    return {
        "language": language,
        "playerCount": player_count,
        "briefing": family["briefing"][language],
        "characters": characters,
        "criminalKey": family["criminal"],
        "scripts": scripts,
        "timeline": [
            {"time": item["time"], "event": item["event"][language]}
            for item in family["timeline"]
        ],
        "solution": family["solution"][language],
        "clues": clues,
    }


def main() -> int:
    for family in FAMILIES:
        folder = OUTPUT / family["key"]
        folder.mkdir(parents=True, exist_ok=True)
        for player_count in (4, 5, 6, 7, 8):
            for language in LANGUAGES:
                variant = build_variant(family, player_count, language)
                path = folder / f"{player_count}-{language}.json"
                path.write_text(
                    json.dumps(variant, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"wrote {len(FAMILIES) * 10} variants to {OUTPUT}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
