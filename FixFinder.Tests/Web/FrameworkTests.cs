using FixFinder.Core;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.Reporting;

namespace FixFinder.Tests;

/// <summary>
/// Vue's components, Angular's templates and Tailwind's classes, each read as saved: every program here has the one mistake
/// the check finds, at its line, or none - and a template's bound attributes, events and components count for the checks of
/// a page's elements as Vue and Angular draw them.
/// </summary>
public class FrameworkTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Saved(string fileName, string code)
    {
        var path = Path.Combine(_temp.Path, fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, code.ReplaceLineEndings("\n"));
        return path;
    }

    private IReadOnlyList<LogicFinding> Found(string fileName, string code, string prefix) =>
        LogicPatterns.Scan(SourceFile.Read(Saved(fileName, code))!).Where(finding => finding.PatternId.StartsWith(prefix, StringComparison.Ordinal)).ToList();

    private static void HasOnly(IReadOnlyList<LogicFinding> found, string? checkId, int line)
    {
        if (checkId is null)
        {
            Assert.True(found.Count == 0, string.Join("; ", found.Select(finding => $"{finding.PatternId} {finding.Line}: {finding.Message}")));
            return;
        }

        Assert.True(found.Count == 1, string.Join("; ", found.Select(finding => $"{finding.PatternId} {finding.Line}: {finding.Message}")));
        Assert.Equal((checkId, line), (found[0].PatternId, found[0].Line));
    }

    // ---- Vue ----

    [Theory]
    [InlineData("<template>\n  <div>\n    <span>{{ name }}\n  </div>\n</template>\n\n<script setup>\ndefineProps({ name: String });\n</script>\n", "vue-element-not-closed", 3)]
    [InlineData("<template>\n  <section>\n    <p>Hello</p></span>\n  </section>\n</template>\n", "vue-element-not-closed", 3)]
    [InlineData("<template>\n  <section>\n    <h1>Marks</h1>\n</template>\n", "vue-element-not-closed", 2)]
    [InlineData("<template>\n  <section>\n    <img src=\"logo.png\" alt=\"Logo\">\n    <MarkList :marks=\"marks\" />\n    <!-- <div> left open in a comment -->\n    <p>{{ marks.length < 3 ? 'few' : 'many' }}</p>\n  </section>\n</template>\n\n<script setup>\nimport MarkList from './MarkList.vue';\ndefineProps({ marks: Array });\n</script>\n", null, 0)]
    [InlineData("<template>\n  <ul>\n    <li v-for=\"item in items\">{{ item }}</li>\n  </ul>\n</template>\n\n<script setup>\ndefineProps({ items: Array });\n</script>\n", "vue-for-without-key", 3)]
    [InlineData("<template>\n  <ul>\n    <li v-for=\"item in items\" :key=\"item.id\">{{ item.name }}</li>\n    <template v-for=\"group in groups\" :key=\"group.id\"><li>{{ group.name }}</li></template>\n  </ul>\n</template>\n\n<script setup>\ndefineProps({ items: Array, groups: Array });\n</script>\n", null, 0)]
    [InlineData("<template>\n  <ul>\n    <li v-for=\"task in tasks\" :key=\"task.id\" v-if=\"!task.done\">{{ task.title }}</li>\n  </ul>\n</template>\n\n<script setup>\ndefineProps({ tasks: Array });\n</script>\n", "vue-if-reads-for", 3)]
    [InlineData("<template>\n  <ul>\n    <li v-for=\"task in tasks\" :key=\"task.id\" v-if=\"showAll\">{{ task.title }}</li>\n  </ul>\n</template>\n\n<script setup>\ndefineProps({ tasks: Array, showAll: Boolean });\n</script>\n", null, 0)]
    [InlineData("<template>\n  <button @click=\"add\">{{ count }}</button>\n</template>\n\n<script setup>\nconst props = defineProps({ count: Number });\nfunction add() {\n  props.count++;\n}\n</script>\n", "vue-prop-changed", 8)]
    [InlineData("<template>\n  <button @click=\"rename\">{{ title }}</button>\n</template>\n\n<script>\nexport default {\n  props: ['title'],\n  methods: {\n    rename() {\n      this.title = 'Renamed';\n    },\n  },\n};\n</script>\n", "vue-prop-changed", 10)]
    [InlineData("<template>\n  <input v-model=\"title\">\n</template>\n\n<script setup>\ndefineProps({ title: String });\n</script>\n", "vue-prop-changed", 2)]
    [InlineData("<template>\n  <input v-model=\"title\">\n</template>\n\n<script setup>\nimport { ref } from 'vue';\nconst props = defineProps({ initial: String });\nconst title = ref(props.initial);\n</script>\n", null, 0)]
    [InlineData("<template>\n  <p>{{ greeting }}</p>\n</template>\n\n<script>\nexport default {\n  data: {\n    greeting: 'Hello',\n  },\n};\n</script>\n", "vue-data-not-a-function", 7)]
    [InlineData("<template>\n  <section></section>\n</template>\n\n<script>\nimport StudentCard from './StudentCard.vue';\n\nexport default {\n  components: { StudentCard },\n};\n</script>\n", "vue-component-not-used", 9)]
    [InlineData("<template>\n  <section></section>\n</template>\n\n<script setup>\nimport StudentCard from './StudentCard.vue';\n</script>\n", "vue-component-not-used", 6)]
    [InlineData("<template>\n  <section><student-card /></section>\n</template>\n\n<script setup>\nimport StudentCard from './StudentCard.vue';\n</script>\n", null, 0)]
    public void EachVueComponentHasTheMistakeTheCheckFindsOrNone(string code, string? checkId, int line) =>
        HasOnly(Found("Card.vue", code, "vue-"), checkId, line);

    [Fact]
    public void AVueTemplateIsReadByThePageChecksAtItsOwnLinesWithItsBindingsCounted()
    {
        const string component = "<template>\n  <figure>\n    <img src=\"logo.png\">\n    <img :src=\"photo\" :alt=\"name\">\n    <button @click=\"save\"><SaveIcon /></button>\n  </figure>\n</template>\n\n<script setup>\nimport SaveIcon from './SaveIcon.vue';\ndefineProps({ photo: String, name: String });\nfunction save() {}\n</script>\n";

        var found = Found("Photo.vue", component, "html-");

        Assert.Equal(("html-image-without-alt", 3), (Assert.Single(found).PatternId, found[0].Line));
    }

    [Fact]
    public void AVueComponentsScriptIsReadByJavaScriptsChecksAtItsOwnLines()
    {
        const string component = "<template>\n  <p>{{ total }}</p>\n</template>\n\n<script setup>\nconst marks = [70, 80];\nlet total = 0;\nfor (let index = 0; index <= marks.length; index++) {\n  total += marks[index];\n}\n</script>\n";

        var found = LogicPatterns.Scan(SourceFile.Read(Saved("Total.vue", component))!);

        var offByOne = Assert.Single(found, finding => finding.PatternId == "logic-off-by-one-length");
        Assert.Equal(8, offByOne.Line);
        Assert.Equal(Path.Combine(_temp.Path, "Total.vue"), offByOne.Fix?.File);
    }

    [Fact]
    public void AVueComponentIsOnlyReadNeverRun()
    {
        var plan = TargetFactory.FromFile(Saved("Only.vue", "<template>\n  <p>Hello</p>\n</template>\n"));

        Assert.True(plan.OnlyRead);
        Assert.Equal(CodeLanguage.Vue, CodeLanguage.Of("Only.vue"));
        Assert.True(CodeLanguage.Vue.IsOnlyRead);
    }

    [Fact]
    public void PastedCodeWithVuesBlocksAndDirectivesIsTakenForVue()
    {
        const string pasted = "<template>\n  <li v-for=\"item in items\" :key=\"item.id\" @click=\"pick(item)\">{{ item.name }}</li>\n</template>\n\n<script setup>\ndefineProps({ items: Array });\n</script>\n";

        Assert.Equal(CodeLanguage.Vue, PastedCode.LanguageOf(pasted));
    }

    [Fact]
    public void AVueComponentsHealthMeasuresItsTemplateAndItsStyles()
    {
        var withStyle = Saved("Styled.vue", "<template>\n  <p>Hi</p>\n</template>\n\n<style scoped>\np { color: red; }\n</style>\n");
        var withoutStyle = Saved("Plain.vue", "<template>\n  <p>Hi</p>\n</template>\n");

        Assert.Equal([HealthArea.Code, HealthArea.Visual, HealthArea.Accessibility, HealthArea.Responsiveness], HealthScore.AreasMeasured(withStyle));
        Assert.Equal([HealthArea.Code, HealthArea.Accessibility], HealthScore.AreasMeasured(withoutStyle));
    }

    // ---- Angular ----

    private const string ListComponent =
        "import { Component } from '@angular/core';\n\n@Component({\n  selector: 'app-list',\n  templateUrl: './list.component.html',\n})\nexport class ListComponent {\n  tasks: { id: number; title: string; done: boolean }[] = [];\n  constructor(private readonly title: string) {}\n  pick(id: number) {}\n}\n";

    [Theory]
    [InlineData("<ul>\n  <li *ngFor=\"let task of tasks\" *ngIf=\"!task.done\">{{ task.title }}</li>\n</ul>\n", "angular-two-structural-directives", 2)]
    [InlineData("<ul>\n  @for (task of tasks) {\n    <li>{{ task.title }}</li>\n  }\n</ul>\n", "angular-for-without-track", 2)]
    [InlineData("<ul>\n  <li *ngFor=\"let task in tasks\">{{ task.title }}</li>\n</ul>\n", "angular-ngfor-in", 2)]
    [InlineData("<p>{{ taks.length }} tasks</p>\n<ul>\n  <li *ngFor=\"let task of tasks\">{{ task.title }}</li>\n</ul>\n", "angular-name-not-in-component", 1)]
    [InlineData("<ul>\n  @for (task of tasks; track task.id) {\n    <li (click)=\"pick(task.id)\" #row>{{ task.title }} {{ title }} {{ row.id }}</li>\n  }\n</ul>\n<ng-container *ngIf=\"tasks.length as count\">{{ count }}</ng-container>\n", null, 0)]
    public void EachAngularTemplateHasTheMistakeTheCheckFindsOrNone(string template, string? checkId, int line)
    {
        Saved("app/list.component.ts", ListComponent);

        HasOnly(Found("app/list.component.html", template, "angular-"), checkId, line);
    }

    [Fact]
    public void AComponentNamingATemplateThatIsNotThereIsSaidAtItsAddress()
    {
        var found = Found("app/list.component.ts", ListComponent.Replace("./list.component.html", "./lists.component.html"), "angular-");

        HasOnly(found, "angular-file-not-there", 5);
    }

    [Fact]
    public void AnAngularTemplatesBindingsEventsAndComponentsCountForThePageChecks()
    {
        Saved("app/list.component.ts", ListComponent);
        const string template = "<img [src]=\"photo\" [alt]=\"title\">\n<img [src]=\"photo\">\n<button (click)=\"pick(1)\"><app-icon></app-icon></button>\n<div (click)=\"pick(2)\">Open</div>\n<app-card (click)=\"pick(3)\"></app-card>\n<label [for]=\"fieldId\">Name</label><input [id]=\"fieldId\">\n<ul><li *ngFor=\"let task of tasks\">{{ task.title }}</li></ul>\n";

        var found = Found("app/list.component.html", template, "html-");

        Assert.Equal([("html-image-without-alt", 2), ("html-click-without-keyboard", 4)], found.Select(finding => (finding.PatternId, finding.Line)).ToList());
    }

    // ---- Tailwind ----

    private const string LoadsTailwind = "<script src=\"https://cdn.tailwindcss.com\"></script>\n";

    [Theory]
    [InlineData("<div class=\"p-4 p-8\">Welcome</div>\n", "tailwind-classes-clash", 2)]
    [InlineData("<div class=\"text-left text-center font-bold\">Welcome</div>\n", "tailwind-classes-clash", 2)]
    [InlineData("<div class=\"p-4 md:p-8 hover:bg-blue-500 bg-white text-left\">Welcome</div>\n", null, 0)]
    [InlineData("<div class=\"px-4 py-2 mt-2 mb-4\">Welcome</div>\n", null, 0)]
    [InlineData("<div class=\"w-[calc(100% - 2rem)]\">Wide</div>\n", "tailwind-space-in-value", 2)]
    [InlineData("<div class=\"w-[calc(100%_-_2rem)] grid-cols-[1fr_2fr]\">Wide</div>\n", null, 0)]
    public void EachPageUsingTailwindHasTheMistakeTheCheckFindsOrNone(string body, string? checkId, int line) =>
        HasOnly(Found("index.html", LoadsTailwind + body, "tailwind-"), checkId, line);

    [Fact]
    public void APageNotUsingTailwindIsNotReadForItsClasses()
    {
        HasOnly(Found("plain/index.html", "<div class=\"p-4 p-8\">Welcome</div>\n", "tailwind-"), null, 0);
    }

    [Fact]
    public void AClassBuiltFromPartsInJsxIsSaidWithTheProgramsOwnExpression()
    {
        Saved("app/tailwind.config.js", "module.exports = { content: ['./src/**/*.jsx'] };\n");
        var found = Found("app/src/Badge.jsx", "export function Badge({ colour, label }) {\n  return <span className={`px-2 bg-${colour}-500`}>{label}</span>;\n}\n", "tailwind-");

        HasOnly(found, "tailwind-class-built-from-parts", 2);
        Assert.Contains("`bg-`", found[0].Message);
        Assert.Contains("colour", found[0].Message);
    }

    [Fact]
    public void AClassBuiltFromPartsIsNotSaidWhenTheProjectSafelistsClasses()
    {
        Saved("safe/tailwind.config.js", "module.exports = { content: ['./src/**/*.jsx'], safelist: [{ pattern: /bg-.+-500/ }] };\n");
        var found = Found("safe/src/Badge.jsx", "export function Badge({ colour, label }) {\n  return <span className={`px-2 bg-${colour}-500`}>{label}</span>;\n}\n", "tailwind-");

        HasOnly(found, null, 0);
    }
}
