import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.*;

/**
 * Runs the main of each class named, one after another, with a 0 typed, and says on a line of its own how each went:
 * its name, then "ended", "still going" after two seconds, or what stopped it, the line of the program it stopped at and those that called it -
 * and after a tab what it printed.
 */
public class RunEach {
    private static final InheritableThreadLocal<ByteArrayOutputStream> PRINTED = new InheritableThreadLocal<>();

    public static void main(String[] classes) throws Exception {
        PrintStream says = new PrintStream(new FileOutputStream(FileDescriptor.out), true, "UTF-8");
        System.setOut(new PrintStream(new OutputStream() {
            @Override public void write(int one) {
                ByteArrayOutputStream mine = PRINTED.get();
                if (mine != null && mine.size() < 2000) mine.write(one);
            }
        }, true, "UTF-8"));

        for (String name : classes) {
            ByteArrayOutputStream printed = new ByteArrayOutputStream();
            String[] how = { "still going" };
            System.setIn(new ByteArrayInputStream("0\n".getBytes(StandardCharsets.UTF_8)));
            Thread running = new Thread(null, () -> {
                PRINTED.set(printed);
                how[0] = howItWent(name);
            }, name, 1 << 20);
            running.setDaemon(true);
            running.start();
            running.join(2000);
            says.println(name + ": " + how[0] + "\t" + printed.toString("UTF-8").replace("\r", "").replace("\n", "\\n"));
        }
        Runtime.getRuntime().halt(0);
    }

    private static String howItWent(String name) {
        try {
            Class.forName(name).getMethod("main").invoke(null);
            return "ended";
        } catch (java.lang.reflect.InvocationTargetException stopped) {
            Throwable why = stopped.getCause();
            String inPackage = name.substring(0, name.lastIndexOf('.') + 1);
            StringJoiner lines = new StringJoiner(", called at line ", " at line ", "").setEmptyValue("");
            for (StackTraceElement each : why.getStackTrace())
                if (each.getClassName().startsWith(inPackage) && each.getLineNumber() > 0 && lines.length() < 200) lines.add(String.valueOf(each.getLineNumber()));
            return why.getClass().getSimpleName() + lines;
        } catch (ReflectiveOperationException none) {
            return "could not be run: " + none;
        }
    }
}
