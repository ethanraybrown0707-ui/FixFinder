-- Coursework: answer each question on the Northwind database.
SELECT CompanyName FROM Customers WHERE Country = 'UK';
SELCT CompanyName FROM Customers;
CREATE VIEW UkOrders AS SELECT o.OrderID FROM Orders o JOIN Customers c ON c.CustomerID = o.CustomerID WHERE c.Country = 'UK';
SELECT COUNT(*) FROM UkOrders;
SELECT CompanyName FROM Customers WHERE Fax = NULL;
