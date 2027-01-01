CREATE TABLE marks (name TEXT PRIMARY KEY, mark INTEGER);
.import --csv marks.csv marks
SELECT name, mark FROM marks ORDER BY name;
