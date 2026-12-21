<div dir="rtl">

# DECISIONS


## 1. החלטות ארכיטקטוניות
#### Backend
- שכבת Service אחת. הקונטרולר מטפל רק בבקשות HTTP, הלוגיקה העסקית והולידציות בService. כך הכל נבדק גם בטסטים ואפשר להשתמש גם במקום אחר בלי לשכפל לוגיקה
- הService מחזיר תוצאה והController ממפה לקודי HTTP
- DTOs בתשובות במקום ישויות EF - על מנת שמבנה התשובה לא יהיה תלוי במסד הנתונים, לא נחשפים שדות פנימיים וגם אין הפניה מעגלית בין בשקה לעובד. (כך גם היה ניתן להסיר את IgnoreCyclesשבא לחפות על הבעיה הזאת)

#### Frontend
- סדר עבודה: קודם תשתית (service + טיפוסים), אחר כך טופס וכפתור – שנבנו עליה.
- LeaveRequestService ו- EmployeeService מרכזים HTTP, כתובת API במקום אחד.
- enums ב-TS (LeaveType, LeaveStatus) במקום ערך מספרי, בלי any.
- state עם signals, subscriptions עם takeUntilDestroyed. בלי NgRx – over-engineering לקומפוננטה אחת.
- אחרי create / approve – עדכון מקומי מתשובת השרת, בלי רענון של כל הרשימה.

## 2. הבאג ביתרת החופשה
- מה היה: ב-LeaveRequestsController.Create המשתנה used חושב ולא נעשה בו שימוש – הבדיקה הייתה days > AnnualQuota בלבד. עובדת עם 18/20 ימים מאושרים יכלה להגיש עוד 5.
- התיקון: used + days > AnnualQuota, כאשר used כולל בקשות Vacation במצב Approved או Pending באותה שנה (לפי StartDate).			
- הטסטים: Create_ExceedingRemainingQuota_ReturnsValidationError (נכתב מראש בשביל שחזור הבאג), טסט ש-Pending נספר, וטסט שבקשות משנה קודמת לא נספרות.

## 3. אישור בקשה (approve) ו‑concurrency
- מצבים לא חוקיים: בקשה לא קיימת - 404. בקשה שאינה Pending - 409 Conflict (הבקשה תקינה, המצב לא מאפשר).
- שני אישורים במקביל לאותה בקשה: שינוי הסטטוס הוא אטומי – ExecuteUpdateAsync עם WHERE Id = @id AND Status = Pending. מסד הנתונים מבצע בדיקה+עדכון כפעולה אחת. רק קורא אחד יעדכן שורה, השני מקבל 0 שורות - 409. עובד זהה ב-SQLite ו-PostgreSQL.
- שתי בקשות שונות שיחד חורגות מהמכסה: כיוון ש-Pending נספרים כבר ביצירה, אישור לא משנה את סך הימים – החריגה נחסמת ב-Create. בדיקת המכסה החוזרת באישור מגינה רק על מקרה שבו המכסה הוקטנה בינתיים. 
- בPG הייתי עוטפת בcreate ו- Approve בטרנזקציה שנועלת את שורות העובד וכותבת למסד הנתונים

## 4. על מה ויתרתי בגלל הזמן
- נעילה אמיתית ב-Create וטסט מקביליות מול PostgreSQL ב-Testcontainers.
- טסטים ל-Frontend: לפחות ל-dateRangeValidator ו-countDays (פונקציות טהורות – זול וחשוב).
- Reject endpoint, אימות והרשאות (כרגע כל אחד יכול לאשר כל בקשה).
- r.StartDate.Year לא מנצל אינדקס – בהיקף גדול הייתי משווה לטווח תאריכים.
- בדיקת חפיפה בין בקשות: כרגע עובד יכול להגיש שתי בקשות שהתאריכים שלהן חופפים, ואז אותם ימים נספרים פעמיים במכסה. הייתי חוסם בקשה שחופפת לבקשה קיימת של אותו עובד, ומחזיר 409.

## 5. שימוש ב‑AI
### איפה AI עזר (כולל prompts)
עבדתי עם Claude בשני תפקידים: Claude (צ'אט) כשותף לתכנון וסקירה, ו-Claude Code מקומי לכתיבת הקוד. כלל עבודה: צעד אחד בכל פרומפט, ההחלטות העסקיות נקבעות על ידי ולא נשארות ל-AI, ו-diff נבדק לפני כל קומיט.
1. טסט אדום לפני תיקון – 	
prompt: "There's a bug in LeaveRequestsController.Create — an employee can go over their
annual quota. Before fixing it, I want a failing test that proves it.
Add a test: employee with a quota of 20 who already has 18 approved vacation days
asks for 5 more — should get BadRequest. Follow the style of the existing test.
Don't fix the bug yet, just run the tests and show me it fails" 
קיבלתי טסט שנכשל כמצופה, ההגבלה המפורשת מנעה מה-AI "לתקן תוך כדי" ושמרה על TDD בהיסטוריה.
2. Refactor בלי over-engineering.
prompt: "The LeaveRequestsController does everything - DB access, logic, validation.
Let's move it into a LeaveRequestService and keep the controller thin.

Keep it simple: no repository layer, no extra packages, just use the DbContext.
Return DTOs instead of EF entities so we can drop IgnoreCycles, and add a check
that EndDate isn't before StartDate. Update the tests and show me the diff."
הגבולות המפורשים ("no repository") היו קריטיים, בלעדיהם AI נוטה להוסיף שכבות.

### איפה דחיתי/תיקנתי הצעה של AI
- הערה שגויה ב-ApproveAsync: Claude Code הצדיק את בדיקת המכסה החוזרת בכך ש"בקשות אחרות אולי אושרו מאז שהבקשה נוצרה". זה שגוי לפי הכלל שקבעתי – Pending כבר נספרים ביצירה, אז מעבר ל-Approved לא משנה את הסכום. ה-AI לא חיבר בין ההחלטה מסעיף 1 להשלכה שלה כאן. תיקנתי את ההערה (הבדיקה רלוונטית רק אם המכסה הוקטנה) ותיעדתי שהבדיקה נמצאת ב-Create.
- אזהרה שגויה על .Year: Claude טען ש-EF Core עלול לא לתרגם r.StartDate.Year ל-SQL ב-SQLite. הטסטים עברו – EF Core 8 מתרגם זאת (strftime ב-SQLite, date_part ב-PostgreSQL). השארתי את הקוד. ההערה הנכונה היחידה (לא sargable) נכנסה לסעיף 4. לקח: טענה טכנית של AI מאמתים בהרצה.

### אבטחה
- SQL Injection – LeaveRequestsController.cs שורות 38–39 (המקור), endpoint Search: הפרמטר name שורשר ישירות ל-FromSqlRaw. קלט כמו ' OR 1=1 -- החזיר את כל הבקשות, ובמסדים מסוימים אפשר אף לשנות/למחוק נתונים. תיקון: שאילתת LINQ רגילה ב-Service – EF שולח את הערך כפרמטר. נוסף טסט עם קלט זדוני.
- ללא אימות/הרשאות – כל אחד יכול לאשר כל בקשה. מחוץ להיקף, מתועד בסעיף 4.

## 6. הוראות הרצה
- עבדתי מול SQLite:
	cd backend
$env:Database__Provider="Sqlite"; dotnet test
$env:Database__Provider="Sqlite"; dotnet run --project src/LeaveManagement.Api
- אם המודל השתנה – למחוק את leave.db.

</div>
