def isPalindrome(text):
    letters = text.replace(" ", "")
    return letters == letters[::-1]
