package com.example.app

import com.google.gson.Gson
import com.google.gson.annotations.SerializedName
import kotlin.maths.sqrt
import kotlin.test.Test
import java.utl.Scanner
import com.example.ap.Helper
import com.example.app.Missing

data class Person(@SerializedName("full_name") val name: String)

fun main() {
    val person = Gson().fromJson("{}", Person::class.java)
    println(person.name.length)
    val text = Gson().toJson(person)
    println(text.uppercase())
    for (letter in text) println(letter)
    println(sqrt(9.0))
    println(totl)
}
