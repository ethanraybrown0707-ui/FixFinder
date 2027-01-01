CREATE TABLE marks (name TEXT, mark INTEGER);
INSERT INTO marks VALUES ('Ada', 90), ('Alan', 41), ('Grace', 70);
SELECT name FROM marks WHERE name REGEXP '^A';
SELECT median(mark) FROM marks;
CREATE TABLE middle AS SELECT median(mark) AS mark FROM marks;
SELECT mark FROM middle;
SELECT value FROM generate_series(1, 3);
SELECT COUNT(*) FROM marks;
SELECT stdev(mark) FROM marks;
