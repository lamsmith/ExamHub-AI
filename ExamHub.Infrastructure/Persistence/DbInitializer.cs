using ExamHub.Domain.Entities;
using ExamHub.Domain.Enums;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ExamHub.Infrastructure.Persistence;

public static class DbInitializer
{
    public static async Task SeedAsync(IServiceProvider services, bool seedDevelopmentDemoData = false)
    {
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("DbInitializer");
        var context = provider.GetRequiredService<ApplicationDbContext>();

        try
        {
            if (context.Database.IsRelational())
            {
                await context.Database.MigrateAsync();
            }
            else
            {
                await context.Database.EnsureCreatedAsync();
            }

            var roleManager = provider.GetRequiredService<RoleManager<IdentityRole>>();
            var userManager = provider.GetRequiredService<UserManager<IdentityUser>>();

            string[] roles = ["Admin", "Tutor", "Student"];
            foreach (var role in roles)
            {
                if (!await roleManager.RoleExistsAsync(role))
                {
                    await roleManager.CreateAsync(new IdentityRole(role));
                }
            }

            if (seedDevelopmentDemoData)
            {
                await EnsureUserAsync(userManager, "admin@examhub.local", "Admin123!", "Admin");
                await EnsureUserAsync(userManager, "tutor@examhub.local", "Tutor123!", "Tutor");
                var student = await EnsureUserAsync(userManager, "student@examhub.local", "Student123!", "Student");

                if (!await context.Exams.AnyAsync())
                {
                    await SeedSampleExamsAsync(context, student.Id);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "An error occurred while migrating or seeding the database.");
            if (!seedDevelopmentDemoData)
            {
                // Fail fast outside Development so production never runs against an unmigrated schema.
                throw;
            }
        }
    }

    private static async Task<IdentityUser> EnsureUserAsync(
        UserManager<IdentityUser> userManager,
        string email,
        string password,
        string role)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user == null)
        {
            user = new IdentityUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true
            };
            var result = await userManager.CreateAsync(user, password);
            if (result.Succeeded)
            {
                await userManager.AddToRoleAsync(user, role);
            }
        }
        else if (!await userManager.IsInRoleAsync(user, role))
        {
            await userManager.AddToRoleAsync(user, role);
        }

        return user;
    }

    private static async Task SeedSampleExamsAsync(ApplicationDbContext context, string studentUserId)
    {
        // 1. Reading Exam with Markdown Passage
        var passage = new Passage(
            "The Evolution of Renewable Energy Grids",
            """
            ### Paragraph 1: Decentralization of Power
            Over the past two decades, global electricity networks have transitioned from centralized fossil-fuel power stations toward distributed renewable generation. Solar photovoltaic (PV) panels and onshore wind turbines now supply a significant share of peak daytime demand in many industrialized nations.

            ### Paragraph 2: The Grid Intermittency Challenge
            Despite rapid cost reductions, solar and wind power introduce supply variability—commonly referred to as **intermittency**. Unlike thermal plants that can dispatch power on demand, renewable output fluctuates with weather conditions and daylight cycles.

            ### Paragraph 3: Grid-Scale Storage Solutions
            To stabilize frequency and bridge evening peak demand, utilities increasingly deploy lithium-iron-phosphate (LFP) battery installations and pumped-storage hydroelectricity. Pumped-storage hydro currently accounts for over 90% of global bulk energy storage capacity, although battery installations are growing fastest.
            """);

        context.Passages.Add(passage);

        var readingExam = new Exam(
            "IELTS Academic Reading: Renewable Energy Systems",
            "Assess your academic reading comprehension with passage analysis, True/False/Not Given, and multiple-choice questions.",
            ExamModuleType.Reading,
            durationMinutes: 25,
            passPercentage: 60.0);

        readingExam.AddQuestion(new Question(
            readingExam.Id,
            QuestionType.MultipleChoice,
            "What is the primary challenge associated with solar and wind power discussed in Paragraph 2?",
            "Supply variability due to weather and daylight cycles",
            passageId: passage.Id,
            optionsJson: """["High fuel extraction costs","Supply variability due to weather and daylight cycles","Lack of consumer interest","Excessive carbon emissions"]""",
            explanation: "Paragraph 2 explicitly notes that solar and wind introduce supply variability (intermittency) fluctuating with weather and daylight.",
            sourcePageNumber: 1,
            sourceSnippet: "Despite rapid cost reductions, solar and wind power introduce supply variability—commonly referred to as intermittency."));

        readingExam.AddQuestion(new Question(
            readingExam.Id,
            QuestionType.TrueFalseNotGiven,
            "Lithium-iron-phosphate batteries currently account for more than 90% of global bulk energy storage capacity.",
            "False",
            passageId: passage.Id,
            optionsJson: null,
            explanation: "Paragraph 3 states that pumped-storage hydroelectricity—not batteries—accounts for over 90% of global bulk energy storage capacity.",
            sourcePageNumber: 1,
            sourceSnippet: "Pumped-storage hydro currently accounts for over 90% of global bulk energy storage capacity, although battery installations are growing fastest."));

        readingExam.AddQuestion(new Question(
            readingExam.Id,
            QuestionType.ShortAnswer,
            "What term is used in Paragraph 2 to describe supply variability in renewable power generation?",
            "intermittency",
            passageId: passage.Id,
            optionsJson: null,
            explanation: "Paragraph 2 defines supply variability as 'intermittency'.",
            sourcePageNumber: 1,
            sourceSnippet: "solar and wind power introduce supply variability—commonly referred to as intermittency."));

        readingExam.Publish();

        // 2. General & Writing Assessment
        var generalExam = new Exam(
            "Academic English & Essay Writing Assessment",
            "Combined grammar, comprehension, and IELTS Task 2 essay writing evaluated with AI rubric feedback.",
            ExamModuleType.General,
            durationMinutes: 40,
            passPercentage: 65.0);

        generalExam.AddQuestion(new Question(
            generalExam.Id,
            QuestionType.MultipleChoice,
            "Choose the sentence that demonstrates correct parallel structure in academic writing:",
            "The study analyzed data collection, statistical modeling, and result validation.",
            optionsJson: """["The study analyzed data collection, statistical modeling, and result validation.","The study analyzed collecting data, statistical modeling, and to validate results.","The study analyzed data collection, how to model statistics, and validating.","The study analyzed data, modeled, and validation."]""",
            explanation: "All three items in the series use noun phrases ('data collection, statistical modeling, and result validation').",
            sourcePageNumber: 1,
            sourceSnippet: "Parallel structure requires coordinate ideas to share the same grammatical form."));

        generalExam.AddQuestion(new Question(
            generalExam.Id,
            QuestionType.Essay,
            "Some people believe that universities should focus primarily on practical career skills, while others argue that higher education should pursue broad academic knowledge. Discuss both views and give your own opinion (at least 150 words).",
            "Essay evaluated by AI against Task Response, Coherence, Lexical Resource, and Grammar.",
            explanation: "Address both perspectives with concrete examples and state a clear thesis and conclusion.",
            sourcePageNumber: 2,
            sourceSnippet: "IELTS Writing Task 2 prompt on higher education purpose."));

        generalExam.Publish();

        // 3. Listening Exam
        var listeningExam = new Exam(
            "IELTS Listening Section 1: University Library Orientation",
            "Listen to the orientation briefing and answer the comprehension questions. Playback scrubbing is locked to simulate exam conditions.",
            ExamModuleType.Listening,
            durationMinutes: 20,
            passPercentage: 60.0);

        listeningExam.AddQuestion(new Question(
            listeningExam.Id,
            QuestionType.MultipleChoice,
            "At what time does the main reference desk close on weekdays?",
            "9:00 PM",
            optionsJson: """["5:00 PM","7:30 PM","9:00 PM","11:00 PM"]""",
            explanation: "The librarian announces that weekday reference desk hours run until 9:00 PM.",
            sourcePageNumber: 1,
            sourceSnippet: "Weekday reference support is available from 8:00 AM until 9:00 PM Monday through Friday."));

        listeningExam.AddQuestion(new Question(
            listeningExam.Id,
            QuestionType.ShortAnswer,
            "How many books can an undergraduate student borrow at one time?",
            "15",
            explanation: "Undergraduates may borrow up to 15 items simultaneously for a 3-week loan period.",
            sourcePageNumber: 1,
            sourceSnippet: "Undergraduate students can check out up to 15 books at a time."));

        listeningExam.Publish();

        // 4. Speaking Exam
        var speakingExam = new Exam(
            "IELTS Speaking Part 2: Cue Card Assessment",
            "Record your spoken response using your microphone. Responses are saved for AI & Tutor rubric evaluation.",
            ExamModuleType.Speaking,
            durationMinutes: 15,
            passPercentage: 60.0);

        speakingExam.AddQuestion(new Question(
            speakingExam.Id,
            QuestionType.SpeakingPrompt,
            "Describe a memorable book or article you have read recently. You should say: what it was about, why you decided to read it, what you learned from it, and explain why it was memorable to you.",
            "Spoken response covering all four cue card prompts with clear fluency and vocabulary.",
            explanation: "Speak for 1 to 2 minutes addressing all bullet points on the cue card.",
            sourcePageNumber: 1,
            sourceSnippet: "IELTS Speaking Part 2 long-turn cue card."));

        speakingExam.Publish();

        context.Exams.AddRange(readingExam, generalExam, listeningExam, speakingExam);
        await context.SaveChangesAsync();

        // Seed one overdue Mistake Vault item for the sample student so the Mistake Vault is immediately demonstrable
        var mistakeQuestion = readingExam.Questions.First();
        var mistakeItem = new MistakeVaultItem(studentUserId, mistakeQuestion.Id);
        // Set NextReviewDate to past via reflection or EF property so it appears due immediately
        context.Entry(mistakeItem).Property(m => m.NextReviewDate).CurrentValue = DateTime.UtcNow.AddHours(-2);
        context.MistakeVaultItems.Add(mistakeItem);
        await context.SaveChangesAsync();
    }
}
