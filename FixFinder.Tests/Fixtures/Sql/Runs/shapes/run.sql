.headers on
CREATE TABLE pets (name TEXT, kind TEXT, weight REAL);
INSERT INTO pets VALUES ('Rex', 'dog', 12), ('Tom', NULL, 4.25);
SELECT * FROM pets;
.mode box
SELECT * FROM pets;
.mode column
SELECT name, weight FROM pets ORDER BY weigth;
SELECT name, weight FROM pets ORDER BY weight;
.mode csv
SELECT 'a,b', 'say "hi"', 3;
